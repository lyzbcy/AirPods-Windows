# Offline extraction of the unmodified, pinned USB/IP installer from our EXE.
$script:InstallerHash = '38cad6d4432b52d5bb9409d9ad03b72fdffc4ada4cd3a48fbeca1a2752a8518a'
$script:InstallerSize = 26083632

function Read-UsbIpResource([string]$Executable, [string]$Name, [int]$ExpectedSize, [int]$MaxSize) {
    if (-not ('AirPodsBuddy.ResourceReader' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
namespace AirPodsBuddy {
    public static class ResourceReader {
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr FindResource(IntPtr module, string name, IntPtr type);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern uint SizeofResource(IntPtr module, IntPtr resource);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern IntPtr LoadResource(IntPtr module, IntPtr resource);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern IntPtr LockResource(IntPtr resource);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
        public static byte[] Read(string path, string name, int expectedSize, int maxSize) {
            var module = LoadLibraryEx(path, IntPtr.Zero, 2);
            if (module == IntPtr.Zero) throw new Win32Exception();
            try {
                var resource = FindResource(module, name, new IntPtr(10));
                if (resource == IntPtr.Zero) throw new InvalidOperationException("Resource missing");
                uint size = SizeofResource(module, resource);
                if (size == 0 || size > maxSize || (expectedSize > 0 && size != expectedSize))
                    throw new InvalidOperationException("Unexpected resource size");
                var pointer = LockResource(LoadResource(module, resource));
                if (pointer == IntPtr.Zero) throw new Win32Exception();
                var bytes = new byte[size];
                Marshal.Copy(pointer, bytes, 0, bytes.Length);
                return bytes;
            } finally { FreeLibrary(module); }
        }
    }
}
'@
    }
    # LOAD_LIBRARY_AS_DATAFILE does not execute the supplied image.
    return ,([AirPodsBuddy.ResourceReader]::Read($Executable, $Name, $ExpectedSize, $MaxSize))
}

function Export-UsbIpInstaller {
    param([Parameter(Mandatory)][string]$Executable,
          [Parameter(Mandatory)][string]$Directory)
    $bytes = Read-UsbIpResource ([IO.Path]::GetFullPath($Executable)) 'AIRPODS_USBIP_0981_X64' $script:InstallerSize $script:InstallerSize
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
    if ($hash -ne $script:InstallerHash) { throw 'USB/IP embedded package checksum mismatch' }
    # A fresh private directory makes retries independent of stale extracted files.
    $attempt = Join-Path $Directory ([guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $attempt -Force
    $target = Join-Path $attempt 'USBip-0.9.8.1-x64.exe'
    [IO.File]::WriteAllBytes($target, $bytes)
    $signature = Get-AuthenticodeSignature -LiteralPath $target
    if ($signature.Status -ne 'Valid') {
        Remove-Item -LiteralPath $target -Force
        throw 'USB/IP installer signature verification failed'
    }
    return $target
}

function Export-UsbIpRadioWorker {
    param([Parameter(Mandatory)][string]$Executable,
          [Parameter(Mandatory)][string]$Directory)
    # The caller already trusts this local package. Any future elevated
    # launcher must supply an administrator-protected directory.
    $source = [IO.Path]::GetFullPath($Executable)
    $expected = [Text.Encoding]::ASCII.GetString((Read-UsbIpResource $source 'AIRPODS_RADIO_WORKER_SHA256' 64 64))
    if ($expected -cnotmatch '^[0-9a-f]{64}$') { throw 'Invalid embedded radio worker digest' }
    $bytes = Read-UsbIpResource $source 'AIRPODS_RADIO_WORKER_X64' 0 (50MB)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $digest = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
    if ($digest -cne $expected) { throw 'Embedded radio worker checksum mismatch' }
    $target = Join-Path ([IO.Path]::GetFullPath($Directory)) 'DriverTool.exe'
    $file = [IO.File]::Open($target, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try { $file.Write($bytes, 0, $bytes.Length); $file.Flush($true) }
    finally { $file.Dispose() }
    return $target
}

function Get-UsbIpInstallState {
    param([scriptblock]$ServiceReader = {
        param($name)
        try { return (Get-Service -Name $name -ErrorAction Stop).Status.ToString() }
        catch {
            if ($_.FullyQualifiedErrorId -like 'NoServiceFoundForGivenName,*') { return 'absent' }
            return 'unknown'
        }
    })
    $states = @((& $ServiceReader 'usbip2_ude'), (& $ServiceReader 'usbip2_filter'))
    if ($states -contains 'unknown') { return 'unknown' }
    $registered = @($states | Where-Object { $_ -ne 'absent' }).Count
    if ($registered -eq 0) { return 'absent' }
    if ($registered -eq 1) { return 'incomplete' }
    if ($states[0] -eq 'Running' -and $states[1] -eq 'Running') { return 'running' }
    return 'registered'
}

function Get-UsbIpRecoveryRecordState {
    # Check only existence. The protected diagnostic owns the contents and restoration.
    $unknown = $false
    $directory = Join-Path $env:ProgramData 'AirPodsBuddy-DriverRecovery'
    foreach ($name in 'adapter-recovery.json','virtual-export.txt','virtual-microphone.txt') {
        try {
            $null = Get-Item -LiteralPath (Join-Path $directory $name) -Force -ErrorAction Stop
            return 'record'
        } catch {
            if ($_.CategoryInfo.Category -ne 'ObjectNotFound') { $unknown = $true }
        }
    }
    if ($unknown) { return 'unknown' }
    return 'no-record'
}

function Invoke-UsbIpSetup {
    param([Parameter(Mandatory)][string]$Executable,
          [Parameter(Mandatory)][string]$Directory,
          [scriptblock]$Exporter = { param($exe, $dir) Export-UsbIpInstaller $exe $dir },
          [scriptblock]$Launcher = { param($path)
              Start-Process -FilePath $path -Verb RunAs -PassThru
          },
          [scriptblock]$StateReader = { Get-UsbIpInstallState })
    if ([Environment]::OSVersion.Version.Build -lt 19041 -or
        $env:PROCESSOR_ARCHITECTURE -ne 'AMD64') {
        return @{status='fail';code='unsupported'}
    }
    $before = & $StateReader
    if ($before -in 'running','registered') { return @{status='ok';code='existing'} }
    if ($before -eq 'unknown') { return @{status='fail';code='state-unknown'} }
    try { $installer = & $Exporter $Executable $Directory }
    catch { return @{status='fail';code='verification'} }
    # Keep the verified file locked against writes or replacement while the installer
    # opens it; the official installer owns its UAC, licence and restart prompts.
    $file = $null
    try {
        $file = [IO.File]::Open($installer, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $hash = [BitConverter]::ToString($sha.ComputeHash($file)).Replace('-', '').ToLowerInvariant() }
        finally { $sha.Dispose() }
        if ($hash -ne $script:InstallerHash) { return @{status='fail';code='verification'} }
        try { $process = & $Launcher $installer }
        catch { return @{status='cancelled';code='consent'} }
        try {
            $process.WaitForExit()
            if ($process.ExitCode -eq 3010) { return @{status='ready';code='restart'} }
            if ($process.ExitCode -ne 0) { return @{status='fail';code='installer'} }
        } finally { $process.Dispose() }
        if ((& $StateReader) -in 'running','registered') { return @{status='ok';code='installed'} }
        return @{status='fail';code='unconfirmed'}
    } catch { return @{status='fail';code='worker'} }
    finally { if ($file) { $file.Dispose() } }
}

Export-ModuleMember -Function Export-UsbIpInstaller, Export-UsbIpRadioWorker, Get-UsbIpInstallState, Get-UsbIpRecoveryRecordState, Invoke-UsbIpSetup
