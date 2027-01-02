"""Hidden Windows OpenGL rendering check. No swap chain, game, injection or installation."""
import ctypes as c
from ctypes import wintypes as w
import math
import time
import statistics
import os
import json
import hashlib
import base64
from pathlib import Path

def correlate(blocks, gpu, timings):
    # Read existing telemetry after the timed loops. Never match by GPU index.
    folders = Path(os.environ["ProgramFiles"])/"WhereError"/"Data"/"sessions"
    if not folders.exists():
        return
    samples = {}
    journal = set()
    refreshes = set()
    for log in sorted(folders.glob("*/*.log"),key=lambda p:p.stat().st_mtime,reverse=True)[:4]:
        with log.open("rb") as stream:
            for line in stream:
                token, _, raw = line.rstrip(b"\r\n").partition(b" ")
                if base64.b64encode(hashlib.sha256(raw).digest()) != token:
                    continue
                record = json.loads(raw)
                tick = record.get("utc",0)/1e7-62135596800
                if blocks[0][0] <= tick <= blocks[-1][1]:
                    journal.add(tick)
                at = record.get("sensorUtc",0)/1e7-62135596800
                if not blocks[0][0] <= at <= blocks[-1][1]:
                    continue
                refreshes.add(at)
                metrics = record.get("metrics") or {}
                clock = [v for k,v in metrics.items() if k.startswith(gpu+" | ") and k.endswith(" | GPU Core Clock")]
                if len(clock)==1:
                    samples[at] = clock[0]
    # Approximate proximity to journal sampling, not a claim about the driver start time.
    for label,rows in zip(("light","heavy"),timings):
        if not rows or not journal:
            continue
        # Sensor timestamps are taken after the device reads. Never count a frame twice.
        buckets = {"hardware": [], "journal-only": [], "neither": []}
        for ts,cost in rows:
            if any(-.300 <= ts-end <= .017 for end in refreshes):
                buckets["hardware"].append(cost)
            elif any(-.300 <= ts-end <= .017 for end in journal):
                buckets["journal-only"].append(cost)
            else:
                buckets["neither"].append(cost)
        for kind,values in buckets.items():
            if len(values)>=100:
                print(label,kind,len(values),"P99 %.3f ms"%sorted(values)[math.ceil(.99*len(values))-1],
                      "above 8.33 ms",sum(ms>1000/120 for ms in values))
        near,other = [],[]
        for ts,cost in rows:
            group = near if any(-.300 <= ts-end <= .017 for end in journal) else other
            group.append(cost)
        for kind,group in (("near",near),("outside",other)):
            if group:
                print(label,kind,"journal sample",len(group),"p50 %.3f ms p99 %.3f ms" %
                      (statistics.median(group),sorted(group)[math.ceil(.99*len(group))-1]))
    for begin,end,hz,idx,median in blocks:
        clocks = [v for t,v in sorted(samples.items()) if begin<=t<=end]
        state = "unknown" if len(clocks)<2 else ("mixed" if min(clocks)!=max(clocks) else "sampled-stable")
        print("telemetry",hz,("light","heavy")[idx],"p50 %.3f"%median,"core MHz",clocks,state)
        block = [(ts,ms) for ts,ms in timings[idx] if begin<=ts<=end]
        costs = sorted(ms for _,ms in block)
        tail = costs[-math.ceil(.01*len(costs)):]
        print("draw+wait worst 1%% mean %.3f ms, over budget %d/%d" %
              (statistics.mean(tail),sum(ms>1000/hz for ms in costs),len(costs)))
        if journal:
            for near in (True,False):
                values=sorted(ms for ts,ms in block if any(-.300<=ts-t<=.017 for t in journal)==near)
                if len(values)>=100:
                    print("journal", "near" if near else "outside",len(values),"P99 %.3f ms"%values[math.ceil(.99*len(values))-1])

gl, user, gdi = c.windll.opengl32, c.windll.user32, c.windll.gdi32
ptr = c.c_void_p
def proc(dll, name, result, *args):
    fn = getattr(dll, name)
    fn.restype, fn.argtypes = result, args
    return fn

create = proc(user, "CreateWindowExW", ptr, w.DWORD, w.LPCWSTR, w.LPCWSTR, w.DWORD,
              c.c_int, c.c_int, c.c_int, c.c_int, ptr, ptr, ptr, ptr)
hwnd = create(0,"STATIC","WhereError isolated workload",0x80000000,0,0,960,540,None,None,None,None)
if not hwnd:
    raise c.WinError()
dc = proc(user, "GetDC",ptr,ptr)(hwnd)
ctx = None
bind = proc(gl,"wglMakeCurrent",w.BOOL,ptr,ptr)
try:
    pfd = (c.c_ubyte*40)()
    pfd[0],pfd[2],pfd[4],pfd[9],pfd[23] = 40,1,0x25,32,24
    fmt = proc(gdi,"ChoosePixelFormat",c.c_int,ptr,ptr)(dc,pfd)
    if not fmt or not proc(gdi,"SetPixelFormat",w.BOOL,ptr,c.c_int,ptr)(dc,fmt,pfd):
        raise c.WinError()
    ctx = proc(gl,"wglCreateContext",ptr,ptr)(dc)
    if not ctx or not bind(dc,ctx):
        raise c.WinError()
    renderer = proc(gl,"glGetString",c.c_char_p,w.UINT)(0x1F01)
    print("Renderer",renderer,flush=True)
    if not renderer or b"Generic" in renderer:
        raise RuntimeError("No accelerated OpenGL device")
    gl.glViewport(0,0,960,540)
    gl.glDrawBuffer(0x0405)
    gl.glEnable(0x0BE2)
    gl.glBlendFunc(0x0302,0x0303)
    lists = gl.glGenLists(2)
    for idx, count in enumerate((128,1536)):
        gl.glNewList(lists+idx,0x1300)
        gl.glBegin(4)
        for i in range(count):
            x,y = math.cos(i*0.375)*0.8, math.sin(i*0.269)*0.8
            gl.glColor4ub(i%255,(i*3)%255,220,90)
            for dx,dy in ((-.12,-.1),(.13,-.09),(0,.17)):
                gl.glVertex2f(c.c_float(x+dx),c.c_float(y+dy))
        gl.glEnd()
        gl.glEndList()
    timings = [[], []]
    blocks = []
    light_only = os.environ.get("WE_LIGHT_ONLY") == "1"
    size = int(os.environ.get("WE_FRAMES", "1800" if light_only else "480"))
    if not 100 <= size <= 3600:
        raise ValueError("Use 100 to 3600 measured frames per block")
    periods = [int(x) for x in os.environ.get("WE_HZ","60").split(",")]
    if any(x not in (60,90,120) for x in periods):
        raise ValueError("Use 60, 90 or 120 Hz")
    for r in range(int(os.environ.get("WE_ROUNDS", "3"))):
        hz = periods[r % len(periods)]
        for idx,repeat in enumerate((1,6)):
            if light_only and idx:
                continue
            measurements = []
            submits = []
            waits = []
            start = time.perf_counter()
            for n in range(size+30):
                begin = time.perf_counter()
                gl.glClear(0x4000)
                gl.glLoadIdentity()
                for k in range(repeat):
                    gl.glRotatef(c.c_float(n*0.75+k),c.c_float(0),c.c_float(0),c.c_float(1))
                    gl.glCallList(lists+idx)
                submitted = time.perf_counter()
                gl.glFinish()
                end = time.perf_counter()
                if n>=30:
                    measurements.append((end-begin)*1000)
                    submits.append((submitted-begin)*1000)
                    waits.append((end-submitted)*1000)
                    timings[idx].append((time.time(), measurements[-1]))
                wait = start+(n+1)/hz-time.perf_counter()
                if wait>0:
                    time.sleep(wait)
            if gl.glGetError():
                raise RuntimeError("OpenGL rendering error")
            i99 = math.ceil(.99*len(measurements))-1
            print("tail submit %.3f wait %.3f ms" % (sorted(submits)[i99], sorted(waits)[i99]))
            blocks.append((timings[idx][-size][0],timings[idx][-1][0],hz,idx,statistics.median(measurements)))
            print(r+1,("light","heavy")[idx],hz,"Hz","submit %.3f wait %.3f" % (statistics.median(submits),statistics.median(waits)),"n",len(measurements),"median %.3f ms p99 %.3f ms above16.7 %d" %
                  (statistics.median(measurements), sorted(measurements)[math.ceil(.99*len(measurements))-1],
                   sum(t>1000/60 for t in measurements)),flush=True)
    # Match only times. Keep file reads outside the timed loops.
    log = Path(os.environ["LOCALAPPDATA"]) / "WhereError" / "foreground.tsv"
    ends = []
    if log.exists():
        for line in log.read_text(encoding="utf-8-sig").splitlines()[-100:]:
            fields = line.split("\t")
            if len(fields)==5 and fields[-1].isdigit():
                ends.append(int(fields[-1])/1e7-62135596800)
    for label,frames in zip(("light","heavy"),timings):
        if not frames:
            continue
        near = [ms for ts,ms in frames if any(-.017<=ts-t<=.15 for t in ends)]
        cutoff = sorted(ms for _,ms in frames)[math.ceil(.99*len(frames))-1]
        print(label,"within usage checkpoint",len(near),"of",len(frames),"at or above pooled p99",sum(ms>=cutoff for ms in near),"of",sum(ms>=cutoff for _,ms in frames))
    if os.environ.get("WE_CLOCKS")=="1":
        correlate(blocks,renderer.decode("ascii",errors="replace"),timings)
finally:
    bind(None,None)
    if ctx:
        proc(gl,"wglDeleteContext",w.BOOL,ptr)(ctx)
    proc(user,"ReleaseDC",c.c_int,ptr,ptr)(hwnd,dc)
    proc(user,"DestroyWindow",w.BOOL,ptr)(hwnd)
