#Requires AutoHotkey v2.0

class EmbeddedRadioWorker {
    static resource := "AIRPODS_RADIO_WORKER_X64"
    static directoryAcl := "O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)"

    static Available() {
        return A_IsCompiled && DllCall("FindResourceW", "ptr", 0, "str", this.resource, "ptr", 10, "ptr")
    }

    static ReadResource(name, limit) {
        found := DllCall("FindResourceW", "ptr", 0, "str", name, "ptr", 10, "ptr")
        size := found ? DllCall("SizeofResource", "ptr", 0, "ptr", found, "uint") : 0
        if !size || size > limit
            throw Error("Invalid radio worker resource")
        handle := DllCall("LoadResource", "ptr", 0, "ptr", found, "ptr")
        bytes := handle ? DllCall("LockResource", "ptr", handle, "ptr") : 0
        if !bytes
            throw OSError()
        return {ptr: bytes, size: size}
    }

    static Digest(ptr, size) {
        provider := 0
        if DllCall("bcrypt\BCryptOpenAlgorithmProvider", "ptr*", &provider, "wstr", "SHA256", "ptr", 0, "uint", 0, "int")
            throw Error("Could not initialize radio worker verification")
        hash := Buffer(32)
        try {
            if DllCall("bcrypt\BCryptHash", "ptr", provider, "ptr", 0, "uint", 0, "ptr", ptr, "uint", size,
                "ptr", hash, "uint", hash.Size, "int")
                throw Error("Could not hash radio worker")
        } finally DllCall("bcrypt\BCryptCloseAlgorithmProvider", "ptr", provider, "uint", 0)
        digest := ""
        loop hash.Size
            digest .= Format("{:02x}", NumGet(hash, A_Index - 1, "uchar"))
        return digest
    }

    static ProtectedDirectory(path) {
        sd := 0
        if !DllCall("advapi32\ConvertStringSecurityDescriptorToSecurityDescriptorW", "str", this.directoryAcl,
            "uint", 1, "ptr*", &sd, "ptr", 0)
            throw OSError()
        try {
            attrs := Buffer(24, 0)
            NumPut("uint", 24, attrs, 0)
            NumPut("ptr", sd, attrs, 8)
            if !DllCall("CreateDirectoryW", "str", path, "ptr", attrs) && A_LastError != 183
                throw OSError()
        } finally DllCall("LocalFree", "ptr", sd)
        attrs := DllCall("GetFileAttributesW", "str", path, "uint")
        if attrs = 0xffffffff || !(attrs & 0x10) || attrs & 0x400
            throw Error("Invalid radio worker directory")
        actual := 0, text := 0
        code := DllCall("advapi32\GetNamedSecurityInfoW", "str", path, "uint", 1, "uint", 5,
            "ptr", 0, "ptr", 0, "ptr", 0, "ptr", 0, "ptr*", &actual, "uint")
        if code
            throw OSError(code)
        try {
            if !DllCall("advapi32\ConvertSecurityDescriptorToStringSecurityDescriptorW", "ptr", actual,
                "uint", 1, "uint", 5, "ptr*", &text, "ptr", 0)
                throw OSError()
            try {
                if StrGet(text, "UTF-16") != this.directoryAcl
                    throw Error("The radio worker directory is not administrator-protected")
            } finally DllCall("LocalFree", "ptr", text)
        } finally DllCall("LocalFree", "ptr", actual)
    }

    static KnownFolder(id) {
        folder := Buffer(16), path := 0
        if DllCall("ole32\CLSIDFromString", "wstr", id, "ptr", folder, "int")
            || DllCall("shell32\SHGetKnownFolderPath", "ptr", folder, "uint", 0, "ptr", 0, "ptr*", &path, "int")
            throw Error("Unable to locate a Windows system folder")
        try return StrGet(path, "UTF-16")
        finally DllCall("ole32\CoTaskMemFree", "ptr", path)
    }

    static Executable() {
        if A_PtrSize != 8 || !A_IsAdmin || !this.Available()
            throw Error("The embedded radio worker requires an administrator on Windows x64")
        checksum := this.ReadResource("AIRPODS_RADIO_WORKER_SHA256", 64)
        expected := StrGet(checksum.ptr, checksum.size, "UTF-8")
        if !RegExMatch(expected, "\A[0-9a-f]{64}\z")
            throw Error("Invalid radio worker digest")
        payload := this.ReadResource(this.resource, 50 * 1024 * 1024)
        if this.Digest(payload.ptr, payload.size) != expected
            throw Error("Embedded radio worker did not match its digest")
        dir := this.KnownFolder("{6D809377-6AF0-444B-8957-A3773F02200E}") "\AirPodsBuddy-Radio-" expected
        this.ProtectedDirectory(dir)
        path := dir "\DriverTool.exe"
        handle := DllCall("CreateFileW", "str", path, "uint", 0x40000000, "uint", 0,
            "ptr", 0, "uint", 1, "uint", 0x80, "ptr", 0, "ptr")
        if handle = -1 {
            if A_LastError != 80 && A_LastError != 183
                throw OSError()
        } else {
            written := 0
            try {
                if !DllCall("WriteFile", "ptr", handle, "ptr", payload.ptr, "uint", payload.size, "uint*", &written, "ptr", 0)
                    || written != payload.size || !DllCall("FlushFileBuffers", "ptr", handle)
                    throw OSError()
            } finally DllCall("CloseHandle", "ptr", handle)
        }
        attrs := DllCall("GetFileAttributesW", "str", path, "uint")
        if attrs = 0xffffffff || attrs & 0x410 || FileGetSize(path) != payload.size
            throw Error("Invalid cached radio worker")
        cached := FileRead(path, "RAW")
        if this.Digest(cached.Ptr, cached.Size) != expected
            throw Error("Cached radio worker did not match its digest")
        return {path: path, dir: dir}
    }

    static Start(nonce, owner, recoveryCheck := false) {
        if !RegExMatch(nonce, "\A[0-9a-f]{32}\z") || !IsInteger(owner) || owner <= 0
            throw ValueError("Invalid radio worker invitation")
        worker := this.Executable()
        data := this.KnownFolder("{62AB5D82-FDC1-4DC3-A9DD-070D1D495D97}")
        ; Explicit environment keeps the administrator worker independent of
        ; user-provided runtime hooks, profilers and DLL search paths.
        variables := ["ALLUSERSPROFILE=" data, "DOTNET_BUNDLE_EXTRACT_BASE_DIR=" worker.dir "\runtime",
            "PATH=" A_WinDir "\System32", "ProgramData=" data, "SystemDrive=" SubStr(A_WinDir, 1, 2),
            "SystemRoot=" A_WinDir, "TEMP=" worker.dir, "TMP=" worker.dir, "windir=" A_WinDir]
        size := 2
        for item in variables
            size += StrPut(item, "UTF-16")
        environment := Buffer(size, 0), offset := 0
        for item in variables
            offset += StrPut(item, environment.Ptr + offset, "UTF-16")
        operation := recoveryCheck ? "confirm-recovered" : "radio-session"
        text := '"' worker.path '" ' operation ' --desktop ' nonce ' ' owner
        command := Buffer(StrPut(text, "UTF-16"))
        StrPut(text, command, "UTF-16")
        startup := Buffer(104, 0), process := Buffer(24, 0)
        NumPut("uint", startup.Size, startup)
        ; CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT
        if !DllCall("CreateProcessW", "str", worker.path, "ptr", command, "ptr", 0, "ptr", 0, "int", false,
            "uint", 0x08000400, "ptr", environment, "str", worker.dir, "ptr", startup, "ptr", process)
            throw OSError()
        DllCall("CloseHandle", "ptr", NumGet(process, 0, "ptr"))
        DllCall("CloseHandle", "ptr", NumGet(process, 8, "ptr"))
        return NumGet(process, 16, "uint")
    }
}
