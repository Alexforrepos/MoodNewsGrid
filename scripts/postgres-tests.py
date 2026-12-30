#!/usr/bin/env python3
"""Run PostgreSQL integration tests against a disposable DB; never use application data."""
import os
from pathlib import Path
import secrets
import subprocess
import time

root = Path(__file__).resolve().parent.parent
suffix = secrets.token_hex(4)
name = "mood-quota-test-" + suffix
database = "moodnews_test_" + suffix
password = secrets.token_hex(24)
started = False
try:
    subprocess.run(["docker","run","--rm","-d","--name",name,"-p","127.0.0.1::5432",
         "-e","POSTGRES_DB="+database,"-e","POSTGRES_USER=moodnews","-e","POSTGRES_PASSWORD="+password,
         "postgres:17"],check=True,stdout=subprocess.DEVNULL)
    started=True
    for _ in range(45):
        if subprocess.run(["docker","exec",name,"pg_isready","-U","moodnews","-d",database],
                          stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL).returncode==0:
            break
        time.sleep(1)
    else:
        raise RuntimeError("Disposable PostgreSQL did not become ready.")
    port = subprocess.check_output(["docker","port",name,"5432/tcp"],text=True).strip().split(":")[-1]
    conn = f"Host=127.0.0.1;Port={port};Database={database};Username=moodnews;Password={password}"
    subprocess.run(["dotnet","test","MoodNewsGrid.sln","-c","Release","--filter","FullyQualifiedName~PostgresQuotaTests",
                    "--nologo","--verbosity","minimal"],cwd=root,env={**os.environ,"MOODNEWS_TEST_POSTGRES":conn},check=True)
finally:
    if started:
        subprocess.run(["docker","rm","-f","-v",name],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
