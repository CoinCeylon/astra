"""Run after dotnet build -c Release. Requires Python 3 with no extra packages."""
import http.cookiejar
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parents[1]
with socket.socket() as sock:
    sock.bind(("127.0.0.1", 0))
    PORT = sock.getsockname()[1]
BASE = f"http://127.0.0.1:{PORT}"

def client():
    return urllib.request.build_opener(urllib.request.ProxyHandler({}),
        urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))

def request(agent, path, method="GET", body=None, status=200):
    req = urllib.request.Request(BASE+"/api"+path, method=method,
        headers={"Content-Type":"application/json","X-Asono-Request":"workspace"},
        data=json.dumps(body).encode() if body is not None else None)
    try:
        res = agent.open(req, timeout=8)
    except urllib.error.HTTPError as err:
        res = err
    with res:
        data = res.read()
        assert res.status==status, (method,path,res.status,data[:250])
        return json.loads(data) if data else None

def launch(state):
    proc=subprocess.Popen(["dotnet", str(ROOT/"bin/Release/net10.0/ASono.dll"),"--urls",BASE],
        cwd=ROOT,env={**os.environ,"Asono__DataDirectory":state},stdout=subprocess.DEVNULL)
    try:
        for _ in range(120):
            if proc.poll() is not None: raise RuntimeError("Server stopped during startup")
            try:
                with client().open(BASE,timeout=1) as res: assert b"A-SONO" in res.read()
                return proc
            except urllib.error.URLError: time.sleep(.15)
        raise RuntimeError("Server startup timed out")
    except BaseException:
        stop(proc)
        raise

def stop(proc):
    if proc.poll() is None: proc.terminate()
    proc.wait(timeout=15)

with tempfile.TemporaryDirectory() as state:
    proc=launch(state)
    try:
        a,b=client(),client()
        account={"email":"one@example.test","password":"a strong test passphrase"}
        request(a,"/workspace",status=401)
        request(a,"/auth/register","POST",account)
        assert request(a,"/workspace")["profile"] is None
        request(b,"/auth/register","POST",{**account,"email":"two@example.test"})
        profile={"name":"Test","age":28,"gender":"Prefer not to say","height":170,"weight":68,"activity":"Moderate","conditions":[],"allergies":[]}
        request(a,"/profile","PUT",profile)
        assert request(a,"/analysis/0")["score"]==31
        request(a,"/profile","PUT",{**profile,"conditions":["Hypertension"]})
        assert request(a,"/analysis/0")["score"]==51
        assert request(a,"/analysis/1")["level"]=="Low"
        request(a,"/profile","PUT",{**profile,"allergies":["Fish"]})
        assert request(a,"/analysis/0")["score"]==100
        request(a,"/profile","PUT",{**profile,"age":10},400)
        label=request(a,"/products?q=tuna")[0]
        label["name"]="My test tuna"
        personal=request(a,"/products","POST",label,201)["id"]
        assert request(a,f"/analysis/{personal}")["hit"]==["Fish"]
        assert len(request(a,"/products?q=My%20test"))==1
        assert not request(b,"/products?q=My%20test")
        entry={"id":str(uuid.uuid4()),"day":"2026-12-14","pid":personal,"qty":2}
        request(b,"/diary","POST",entry,400)
        request(a,"/diary","POST",entry)
        request(a,"/diary","POST",entry)
        request(a,"/diary","POST",{**entry,"qty":3},409)
        diary="/diary?day=2026-12-14"
        assert len(request(a,diary))==1 and not request(b,diary)
        request(b,"/diary/"+entry["id"],"DELETE",status=204)
        assert len(request(a,diary))==1
        stop(proc)
        proc=launch(state)
        request(a,"/logout","POST")
        request(a,"/workspace",status=401)
        request(a,"/auth/login","POST",{**account,"password":"wrong"},401)
        request(a,"/auth/login","POST",account)
        assert request(a,"/workspace")["profile"]["allergies"]==["Fish"]
        assert request(a,diary)[0]["qty"]==2
        request(a,"/diary/"+entry["id"],"DELETE",status=204)
        assert not request(a,diary)
        print("PASS: registration, sign-in, profile, risk bands, allergen match, personal labels, search, diary, retry handling, user isolation, restart persistence and logout.")
    finally:
        stop(proc)
