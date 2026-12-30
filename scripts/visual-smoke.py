#!/usr/bin/env python3
"""Start an isolated loopback demo for an optional Puppeteer browser smoke test."""
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import time
import urllib.request

root=Path(__file__).resolve().parent.parent
with socket.socket() as s:
    s.bind(("127.0.0.1",0));port=s.getsockname()[1]
url=f"http://127.0.0.1:{port}"
env={**os.environ,"News__Mode":"Demo","Llm__Enabled":"false","ASPNETCORE_ENVIRONMENT":"Production"}
with tempfile.TemporaryFile() as log:
    server=subprocess.Popen(["dotnet",str(root/"MoodNewsGrid.Web"/"bin"/"Release"/"net10.0"/"MoodNewsGrid.Web.dll"),"--urls",url],
                            cwd=root/"MoodNewsGrid.Web",env=env,stdout=log,stderr=subprocess.STDOUT)
    try:
        for _ in range(60):
            if server.poll() is not None: raise RuntimeError("Demo process exited")
            try:
                with urllib.request.urlopen(url+"/health",timeout=1) as r:
                    if json.load(r)["mode"]=="demo": break
            except OSError:time.sleep(.5)
        else:raise RuntimeError("Demo health timeout")
        subprocess.run(["node",str(root/"scripts"/"visual-smoke.cjs"),url,str(root/"artifacts")],cwd=root,check=True)
    finally:
        server.terminate()
        try:server.wait(timeout=10)
        except subprocess.TimeoutExpired:server.kill();server.wait()
