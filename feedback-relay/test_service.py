import json,threading,unittest,urllib.request,urllib.error
from service import Server,Limits,validate,ValidationError,WeCom
opener=urllib.request.build_opener(urllib.request.ProxyHandler({}))
class Sender:
    def __init__(self): self.calls=[]; self.result='ok'
    def submit(self,c,a): self.calls.append((c,a)); return self.result
class Test(unittest.TestCase):
    def setUp(self):
        self.sender=Sender(); self.server=Server(('127.0.0.1',0),self.sender); self.thread=threading.Thread(target=self.server.serve_forever,daemon=True); self.thread.start(); self.url='http://127.0.0.1:'+str(self.server.server_port)
    def tearDown(self): self.server.shutdown(); self.server.server_close(); self.thread.join()
    def req(self,value,ip='192.0.2.1',path='/feedback'):
        r=urllib.request.Request(self.url+path,data=json.dumps(value).encode(),headers={'Content-Type':'application/json','X-Real-IP':ip})
        try:
            with opener.open(r,timeout=3) as f: return f.status,json.load(f)
        except urllib.error.HTTPError as e: return e.code,json.load(e)
    def test_text(self):
        self.assertEqual(self.req({'content':'AirPodsBuddy v1.9.77 test'}),(200,{'status':'ok'})); self.assertEqual(self.sender.calls,[('AirPodsBuddy v1.9.77 test','')])
    def test_file_result(self):
        self.sender.result='nofile'; self.assertEqual(self.req({'content':'AirPodsBuddy v1.9.77 test','attachment':'synthetic'}),(200,{'status':'nofile'})); self.assertEqual(self.sender.calls[0][1],'synthetic')
    def test_invalid(self):
        for value in [{'content':'other'},{'content':'AirPodsBuddy v1.9.77 test','url':'bad'},{'content':'AirPodsBuddy v1.9.77 '+'x'*3901},{'content':'AirPodsBuddy v1.9.77 test','attachment':'x'*131073}]: self.assertEqual(self.req(value)[0],400)
        self.assertFalse(self.sender.calls)
    def test_rate(self):
        for _ in range(2): self.assertEqual(self.req({'content':'AirPodsBuddy v1.9.77 test'})[0],200)
        self.assertEqual(self.req({'content':'AirPodsBuddy v1.9.77 test'})[0],429)
        self.assertEqual(len(self.sender.calls),2)
    def test_health(self):
        with opener.open(self.url+'/health') as f: self.assertTrue(json.load(f)['ok'])
    def test_global_limits(self):
        clock=[0]; l=Limits(lambda:clock[0]); self.assertTrue(all(l.admit(str(i)) for i in range(6))); self.assertFalse(l.admit('new')); clock[0]=61; self.assertTrue(l.admit('new'))
    def test_failed_file_partial(self):
        w=WeCom('https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=test'); calls=[]
        def post(url,body,ct):
            calls.append((url,ct)); return {'errcode':0} if len(calls)==1 else (_ for _ in ()).throw(RuntimeError())
        w.post=post; self.assertEqual(w.submit('test','log'),'nofile'); self.assertEqual(len(calls),2)
if __name__=='__main__': unittest.main()
