"""AirPods feedback-only relay. No storage or arbitrary upstream URLs."""
import collections, http.server, ipaddress, json, os, re, threading, time, urllib.request, uuid

MAX_BODY=262144
MAX_ATTACHMENT=131072
PATH='/feedback'
class ValidationError(ValueError): pass

def validate(data):
    if not isinstance(data,dict) or set(data)-{'content','attachment'} or 'content' not in data: raise ValidationError()
    content=data['content']; attachment=data.get('attachment','')
    if not isinstance(content,str) or not isinstance(attachment,str): raise ValidationError()
    if not re.match(r'^AirPodsBuddy v\d+\.\d+\.\d+(?: |\n)',content): raise ValidationError()
    if not 1<=len(content.encode('utf-8'))<=3900 or len(attachment.encode('utf-8'))>MAX_ATTACHMENT: raise ValidationError()
    if '\x00' in content or '\x00' in attachment: raise ValidationError()
    return content,attachment

class Limits:
    def __init__(self, now=time.monotonic):
        self.now=now; self.lock=threading.Lock(); self.by_ip={}; self.total=collections.deque()
    def admit(self,ip):
        now=self.now()
        with self.lock:
            while self.total and now-self.total[0]>=60: self.total.popleft()
            for k,q in list(self.by_ip.items()):
                while q and now-q[0]>=60: q.popleft()
                if not q: del self.by_ip[k]
            q=self.by_ip.get(ip)
            if len(self.total)>=6 or (q and len(q)>=2): return False
            self.total.append(now); self.by_ip.setdefault(ip,collections.deque()).append(now); return True

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self,*args,**kwargs): return None

class WeCom:
    def __init__(self,webhook):
        if not re.fullmatch(r'https://qyapi\.weixin\.qq\.com/cgi-bin/webhook/send\?key=[a-zA-Z0-9-]+',webhook): raise ValueError('invalid configured webhook')
        self.webhook=webhook; self.opener=urllib.request.build_opener(NoRedirect())
    def post(self,url,body,content_type):
        req=urllib.request.Request(url,data=body,headers={'Content-Type':content_type},method='POST')
        with self.opener.open(req,timeout=10) as r:
            reply=json.loads(r.read(65536))
        if reply.get('errcode')!=0: raise RuntimeError('upstream rejected')
        return reply
    def send_json(self, value):
        return self.post(self.webhook,json.dumps(value,ensure_ascii=False).encode(),'application/json; charset=utf-8')
    def submit(self,content,attachment):
        self.send_json({'msgtype':'markdown','markdown':{'content':content}})
        if not attachment: return 'ok'
        try:
            boundary='apb'+uuid.uuid4().hex
            body=(f'--{boundary}\r\nContent-Disposition: form-data; name="media"; filename="AirPodsBuddy-log.txt"\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n').encode()+attachment.encode('utf-8')+(f'\r\n--{boundary}--\r\n').encode()
            result=self.post(self.webhook.replace('/send?','/upload_media?')+'&type=file',body,'multipart/form-data; boundary='+boundary)
            media_id=result.get('media_id')
            if not isinstance(media_id,str) or not media_id: raise RuntimeError('no media receipt')
            self.send_json({'msgtype':'file','file':{'media_id':media_id}})
            return 'ok'
        except Exception: return 'nofile'

class Handler(http.server.BaseHTTPRequestHandler):
    timeout=12
    def log_message(self,*args): pass
    def reply(self,status,data):
        raw=json.dumps(data,separators=(',',':')).encode(); self.send_response(status); self.send_header('Content-Type','application/json'); self.send_header('Content-Length',str(len(raw))); self.send_header('Cache-Control','no-store'); self.end_headers(); self.wfile.write(raw)
    def do_GET(self):
        if self.path=='/health': self.reply(200,{'service':'airpods-feedback','schema':1,'ok':True})
        else: self.reply(404,{'status':'not_found'})
    def do_POST(self):
        if self.path!=PATH: return self.reply(404,{'status':'not_found'})
        try:
            if self.headers.get('Transfer-Encoding') or self.headers.get_content_type()!='application/json': raise ValidationError()
            n=int(self.headers.get('Content-Length','0'))
            if not 0<n<=MAX_BODY: raise ValidationError()
            content,attachment=validate(json.loads(self.rfile.read(n)))
            ip=str(ipaddress.ip_address(self.headers.get('X-Real-IP',self.client_address[0])))
        except (ValueError,UnicodeError,TimeoutError): return self.reply(400,{'status':'invalid'})
        if not self.server.limits.admit(ip): return self.reply(429,{'status':'rate_limited'})
        try: result=self.server.sender.submit(content,attachment)
        except Exception: return self.reply(502,{'status':'fail'})
        self.reply(200,{'status':result})

class Server(http.server.ThreadingHTTPServer):
    allow_reuse_address=True
    def __init__(self,addr,sender,limits=None):
        self.sender=sender; self.limits=limits or Limits(); self.slots=threading.BoundedSemaphore(4); super().__init__(addr,Handler)
    def process_request(self,request,address):
        if not self.slots.acquire(blocking=False):
            self.shutdown_request(request); return
        try: super().process_request(request,address)
        except BaseException: self.slots.release(); raise
    def process_request_thread(self,request,address):
        try: super().process_request_thread(request,address)
        finally: self.slots.release()

def main():
    sender=WeCom(os.environ['AIRPODS_FEEDBACK_WEBHOOK']); Server(('127.0.0.1',18785),sender).serve_forever()
if __name__=='__main__': main()
