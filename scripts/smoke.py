#!/usr/bin/env python3
"""Isolated Docker smoke test: offline demo and Live PostgreSQL reads, never external RSS or LLM."""
import html
import http.cookiejar
import json
import os
import re
import secrets
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
import sys
import uuid

def sh(*args):
    return subprocess.check_output(["docker", *args], text=True).strip()

suffix = secrets.token_hex(4)
net, db, demo, live = ("mood-smoke-" + key + "-" + suffix for key in ("net", "db", "demo", "live"))
image = os.environ.get("MOODNEWS_IMAGE", "moodnewsgrid:0.2.0-preview")
password = secrets.token_hex(24)
containers = []
network = False

def start(name, *args):
    sh("run", "-d", "--rm", "--name", name, *args)
    containers.append(name)

def ready(check, attempts=45):
    for _ in range(attempts):
        try:
            if check():
                return
        except (OSError, subprocess.CalledProcessError, RuntimeError):
            pass
        time.sleep(1)
    raise RuntimeError("Service did not become ready")

def open_client(container):
    base = "http://" + sh("port", container, "8080/tcp").splitlines()[0]
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
    def request(path, form=None, expected=200):
        data = urllib.parse.urlencode(form).encode() if form is not None else None
        try:
            with opener.open(urllib.request.Request(base + path, data=data), timeout=45 if form is not None else 5) as response:
                status, body = response.status, response.read().decode()
        except urllib.error.HTTPError as err:
            status, body = err.code, err.read().decode()
        if status != expected:
            raise RuntimeError(f"{path}: expected {expected}, got {status}")
        return html.unescape(body)
    ready(lambda: json.loads(request("/health"))["status"] == "healthy")
    return request

def token(page):
    match = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', page)
    if not match: raise RuntimeError("CSRF token missing")
    return match.group(1)

try:
    sh("network", "create", net); network = True
    start(demo, "--network", net, "-p", "127.0.0.1::8080",
          "-e", "ASPNETCORE_URLS=http://+:8080", "-e", "News__Mode=Demo", image)
    browse = open_client(demo)
    assert json.loads(browse("/health"))["mode"] == "demo"
    page = browse("/News?mood=Joyful")
    assert "Демонстрация" in page and "Версии ещё нет" in page
    href = re.search(r'href="(/News/Details/[^"]+)"', page).group(1)
    detail = browse(href)
    assert "Показать демоверсию" in detail
    uid = re.search(r'/News/Details/([0-9a-f-]+)', href).group(1)
    path = f"/News/Generate/{uid}?mood=Joyful"
    browse(path, {}, expected=400)
    for _ in range(2):
        result = browse(path, {"__RequestVerificationToken":token(detail)})
        assert "Из кэша" in result
    print("1. offline demo, navigation, CSRF, explicit generation and cache: OK",flush=True)

    start(db, "--network", net, "-e", "POSTGRES_DB=moodnews", "-e", "POSTGRES_USER=moodnews",
          "-e", "POSTGRES_PASSWORD=" + password, "postgres:17")
    ready(lambda: sh("exec", db, "pg_isready", "-U", "moodnews", "-d", "moodnews"))
    start(live, "--network", net, "-p", "127.0.0.1::8080",
          "-e", "ASPNETCORE_URLS=http://+:8080", "-e", "News__Mode=Live",
          "-e", f"ConnectionStrings__Default=Host={db};Database=moodnews;Username=moodnews;Password={password}",
          "-e", "Llm__Enabled=false", image)
    browse_live = open_client(live)
    assert json.loads(browse_live("/health"))["mode"] == "live"
    assert "Пока ничего не найдено" in browse_live("/News")
    article = str(uuid.uuid4())
    query = f"""INSERT INTO "NewsItems" ("Id","Title","OriginalText","SourceUrl","SourceName","PublishedAt","FetchedAt")
        VALUES ('{article}','Synthetic migration test','Generated fixture, 12 items.','https://example.invalid/live-fixture','Fixture',CURRENT_TIMESTAMP,CURRENT_TIMESTAMP);"""
    sh("exec", db, "psql", "-U", "moodnews", "-d", "moodnews", "-v", "ON_ERROR_STOP=1", "-c", query)
    assert "Synthetic migration test" in browse_live("/News?search=Synthetic")
    detail_live = browse_live(f"/News/Details/{article}?mood=Joyful")
    assert "Генерация выключена" in detail_live
    result = browse_live(f"/News/Generate/{article}?mood=Joyful", {"__RequestVerificationToken":token(detail_live)})
    assert "Генерация выключена" in result
    assert sh("exec", db, "psql", "-U", "moodnews", "-d", "moodnews", "-At", "-c", 'SELECT COUNT(*) FROM "NewsRewrites";') == "0"
    print("2. clean PostgreSQL migration, Live reads, generation safely disabled: OK",flush=True)
    if "--live-rss" in sys.argv:
        before = browse_live("/News")
        refreshed = browse_live("/News/Refresh", {"__RequestVerificationToken":token(before)})
        statuses = re.findall(r"(\d+) из (\d+) доступны", refreshed)
        if statuses:
            print("Optional real public RSS check: " + statuses[0][0] + " of " + statuses[0][1] + " sources reachable; LLM disabled.",flush=True)
            listing = re.search(r'<ul class="feed-list">(.*?)</ul>', refreshed, flags=re.S)
            if listing:
                for source, status in re.findall(r'<li>\s*<span>([^<]+)</span>\s*<span[^>]*>([^<]+)</span>\s*</li>', listing.group(1)):
                    print("  " + source.strip() + ": " + status.strip(),flush=True)
        else:
            print("Optional real public RSS check: no source status rendered.",flush=True)
    # New app process sharing the test DB; never click Generate in this step.
    subprocess.run(["docker","rm","-f","-v",live],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,check=True)
    containers.remove(live)
    start(live, "--network", net, "-p", "127.0.0.1::8080",
          "-e", "ASPNETCORE_URLS=http://+:8080", "-e", "News__Mode=Live",
          "-e", f"ConnectionStrings__Default=Host={db};Database=moodnews;Username=moodnews;Password={password}",
          "-e", "Llm__Enabled=true", "-e", "Llm__ApiKey=fixture-not-a-real-key", "-e", "Llm__Model=fixture/model",
          "-e", "Llm__DailyRequestLimit=4", image)
    with_quota = open_client(live)
    quota_page = with_quota(f"/News/Details/{article}?mood=Joyful")
    assert "Запросы сегодня (UTC): 0 из 4" in quota_page
    assert "Создать версию" in quota_page
    assert sh("exec", db, "psql", "-U", "moodnews", "-d", "moodnews", "-At", "-c", 'SELECT COUNT(*) FROM "LlmDailyUsage";') == "0"
    print("3. Live quota indicator, retained DB data after restart, GET does not reserve an attempt: OK",flush=True)
except Exception:
    for name in (demo, live):
        if name in containers:
            process = subprocess.run(["docker","logs","--tail","45",name],capture_output=True,text=True)
            print((process.stdout+process.stderr).replace(password,"[redacted]"))
    raise
finally:
    for name in reversed(containers):
        subprocess.run(["docker","rm","-f","-v",name], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    if network:
        subprocess.run(["docker","network","rm",net],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
