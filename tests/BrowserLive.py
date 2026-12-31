"""Local, isolated, bounded browser workload. No connection to an existing profile."""
import os
from pathlib import Path
import subprocess
import tempfile
import time
import ctypes as c
import re
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

browser = next(p for p in [
    Path(os.environ['ProgramFiles'])/'Google/Chrome/Application/chrome.exe',
    Path(os.environ['ProgramFiles(x86)'])/'Microsoft/Edge/Application/msedge.exe'
] if p.exists())
memory = (c.c_ulonglong*8)()
memory[0] = c.sizeof(memory)
if not c.windll.kernel32.GlobalMemoryStatusEx(c.byref(memory)) or memory[2] < 3*1024**3:
    raise SystemExit("Insufficient free memory for this optional load")
with tempfile.TemporaryDirectory(prefix="WE-browser-") as tmp:
    root = Path(tmp)
    page = root/'load.html'
    page.write_text("""<!doctype html><meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; img-src 'self'">
<body><main></main><script>
let buffers = [];
const area=document.querySelector('main');
function next() {
    const bytes=new Uint8Array(8*1024*1024);
    for(let i=0;i<bytes.length;i+=4096)bytes[i]=buffers.length+1;
    buffers.push(bytes);
    area.textContent=buffers.length*8+' MiB retained';
    if(buffers.length<16)setTimeout(next,2000);
}
setTimeout(next,500);
</script><img src="/wait">""",encoding="utf-8")
    class Handler(BaseHTTPRequestHandler):
        def log_message(self,*args):
            pass
        def do_GET(self):
            if self.path == '/':
                self.send_response(200)
                self.send_header('Content-Type','text/html')
                self.end_headers()
                self.wfile.write(page.read_bytes())
            else:
                if self.path == '/wait':
                    time.sleep(34)
                self.send_error(404)
    server = ThreadingHTTPServer(('127.0.0.1',0),Handler)
    threading.Thread(target=server.serve_forever,daemon=True).start()
    start = time.monotonic()
    p = subprocess.run([str(browser),'--headless=new','--disable-background-networking',
        '--disable-component-update','--disable-sync','--no-first-run','--no-default-browser-check',
        '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1','--no-proxy-server','--disable-extensions','--mute-audio',
        '--user-data-dir='+str(root/'profile'),'--timeout=40000','--dump-dom','http://127.0.0.1:%d/'%server.server_port],
        stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=60)
    server.shutdown()
    server.server_close()
    if p.returncode or not re.search(b'<main>128 MiB retained</main>',p.stdout):
        raise RuntimeError("Browser did not complete the local workload")
    print("Browser",browser.name,"128 MiB retained after",round(time.monotonic()-start,1),"s")
    time.sleep(2)
