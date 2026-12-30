#!/usr/bin/env python3
"""Verify the actual portable zip with patched shared frameworks and disposable loopback demo."""
import json
import pathlib
import secrets
import subprocess
import tempfile
import time
import urllib.request
import zipfile

root = pathlib.Path(__file__).resolve().parent.parent
target = root / "artifacts/MoodNewsGrid-0.2.0-preview-web.zip"
name = "mood-release-zip-" + secrets.token_hex(4)
with tempfile.TemporaryDirectory(prefix="mood-zip-test-") as directory:
    with zipfile.ZipFile(target) as archive:
        assert archive.testzip() is None
        archive.extractall(directory)
    app = pathlib.Path(directory) / "MoodNewsGrid-0.2.0-preview"
    app.chmod(0o755)
    runtime = json.loads((app / "MoodNewsGrid.Web.runtimeconfig.json").read_text())["runtimeOptions"]
    assert runtime["rollForward"] == "LatestPatch"
    assert all(f["version"] == "10.0.16" for f in runtime["frameworks"])
    started = False
    try:
        subprocess.run(["docker","run","--rm","-d","--name",name,"--user","app",
                        "-p","127.0.0.1::8080","-e","ASPNETCORE_URLS=http://+:8080",
                        "-v",str(app)+":/app:ro","-w","/app","mcr.microsoft.com/dotnet/aspnet:10.0.16",
                        "dotnet","MoodNewsGrid.Web.dll"],check=True,stdout=subprocess.DEVNULL)
        started = True
        host = subprocess.check_output(["docker","port",name,"8080/tcp"],text=True).strip().splitlines()[0]
        base = "http://" + host
        for _ in range(30):
            try:
                with urllib.request.urlopen(base + "/health", timeout=2) as resp:
                    if json.load(resp)["mode"] == "demo": break
            except OSError: time.sleep(1)
        else: raise RuntimeError("Portable zip failed to start")
        with urllib.request.urlopen(base + "/", timeout=5) as resp:
            page = resp.read().decode()
            assert "MoodNewsGrid" in page and "Демонстрация" in page
        print("Portable zip: patched .NET runtime, demo health and page verified")
    finally:
        if started: subprocess.run(["docker","rm","-f","-v",name],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
