"""Installs the plugin in a real Jellyfin server running in Docker and uses it the way a person would.

Usage: run.py <docker image> <plugin dll>
"""
import functools
import http.server
import json
import os
import pathlib
import secrets
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

IMAGE, DLL = sys.argv[1], sys.argv[2]
ROOT = pathlib.Path(__file__).parents[2]
URL = "http://127.0.0.1:18096"
NAME = "smart-library-test"
PLUGIN_ID = "6f0c2a52-58c1-4c1e-9f0b-7d6a4f3f2b19"
VIDEOS = [
    "Quiet.River.1984.1080p-OTHER.mkv",
    "copy/quiet.river.1984.720p.mkv",
    "Station 13 (1995)/Station 13 (1995).mkv",
    "Harbor Lights (2024)/Season 01/Harbor.Lights.S01E01.1080p.mkv",
    "Harbor.Lights.S01E02.720p.mkv",
    "Harbor.Lights.S01E02.2160p.mkv",
    "Vale.Dourado.Cap.045.720p.mkv",
]
BASE = [
    ("Movie", "Quiet River (1984)", 0, 0, 1984, 2),
    ("Movie", "Station 13 (1995)", 0, 0, 1995, 1),
    ("Series", "Harbor Lights", 0, 0, 2024, 0),
    ("Episode", "Harbor Lights", 1, 1, False, 1),
    ("Episode", "Harbor Lights", 1, 2, False, 2),
    ("Series", "Vale Dourado", 0, 0, None, 0),
    ("Episode", "Vale Dourado", 1, 45, False, 1),
]
token = ""


def call(method, path, body=None, raw=False):
    auth = 'MediaBrowser Client="test", Device="test", DeviceId="test", Version="1"' + (f', Token="{token}"' if token else "")
    request = urllib.request.Request(
        URL + path,
        method=method,
        data=None if body is None else json.dumps(body).encode(),
        headers={"Authorization": auth, "Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=30) as response:
        data = response.read()
    return data if raw else json.loads(data) if data else None


def check(what, passed, detail=""):
    if not passed:
        sys.exit(f"FAILED: {what}\nlast state: {detail}")
    print("ok:", what, flush=True)


def wait(what, condition, seconds=180):
    deadline, last = time.time() + seconds, None
    while time.time() < deadline:
        try:
            last = condition()
            if last is True:
                print("ok:", what, flush=True)
                return
        except (urllib.error.URLError, OSError, ValueError) as error:
            last = error
        time.sleep(2)
    status = None
    try:
        status = call("GET", "/SmartLibrary/Status")
    except (urllib.error.URLError, OSError, ValueError) as error:
        status = error
    sys.exit(f"FAILED: {what}\nlast state: {last}\nstatus: {status}")


def items():
    found = call("GET", "/Items?recursive=true&includeItemTypes=Movie,Series,Episode&fields=Path,MediaSources")["Items"]
    return [i for i in found if "/.jellyfin-smart-library/" in i.get("Path", "")]


def summary():
    return sorted((
        (i["Type"], i.get("SeriesName") or i["Name"], i.get("ParentIndexNumber") or 0, i.get("IndexNumber") or 0,
         i["Type"] != "Episode" and i.get("ProductionYear"), len(i.get("MediaSources") or []))
        for i in items()), key=str)


def expect(what, wanted, seconds=180):
    wait(what, lambda: (lambda got: True if got == sorted(wanted, key=str) else got)(summary()), seconds)


def status_is(ok, text):
    def condition():
        status = call("GET", "/SmartLibrary/Status")
        return True if status["IsOk"] == ok and text in status["Message"] else status
    return condition


def make_clip(path, seconds):
    subprocess.run(
        ["ffmpeg", "-v", "error", "-f", "lavfi", "-i", f"testsrc=duration={seconds}:size=320x180:rate=10", "-c:v", "libx264", path],
        check=True)


work = pathlib.Path(tempfile.mkdtemp(prefix="smart-library-"))
media, view = work / "drive/media", work / "drive/.jellyfin-smart-library"
clip, long_clip = work / "clip.mkv", work / "long.mkv"
make_clip(clip, 2)
make_clip(long_clip, 9)
for video in VIDEOS:
    (media / video).parent.mkdir(parents=True, exist_ok=True)
    shutil.copy(clip, media / video)
    os.utime(media / video, (time.time() - 3600,) * 2)
(media / "Harbor.Lights.S01E02.720p.pt-BR.srt").write_text("1\n00:00:00,000 --> 00:00:01,000\nOi\n", encoding="utf-8")
# A paused download: the full size is reserved, but only part of it was written.
paused = media / "Harbor.Lights.S01E04.mkv"
paused.write_bytes(clip.read_bytes()[:clip.stat().st_size // 2])
os.truncate(paused, clip.stat().st_size)
os.utime(paused, (time.time() - 3600,) * 2)
(media / "console.iso").write_bytes(b"x")


def source_files():
    return sorted(str(p.relative_to(media)) for p in media.rglob("*"))


original = source_files()

# The repository Jellyfin installs from, as published in a release.
subprocess.run([sys.executable, ROOT / "build/package.py", DLL, work / "repository", "http://host.docker.internal:18097"], check=True)
handler = functools.partial(http.server.SimpleHTTPRequestHandler, directory=work / "repository")
threading.Thread(target=http.server.ThreadingHTTPServer(("0.0.0.0", 18097), handler).serve_forever, daemon=True).start()

# Without DNS the server cannot look the invented titles up on the internet.
subprocess.run(
    ["docker", "run", "-d", "--name", NAME, "-p", "127.0.0.1:18096:8096", "--dns", "127.0.0.1",
     "--add-host", "host.docker.internal:host-gateway", "-v", f"{work}/drive:{work}/drive", IMAGE],
    check=True)
try:
    wait("server started", lambda: call("GET", "/Startup/User") is not None)
    password = secrets.token_hex(12)
    call("POST", "/Startup/Configuration", {"UICulture": "en-US", "MetadataCountryCode": "US", "PreferredMetadataLanguage": "en"})
    call("POST", "/Startup/User", {"Name": "test", "Password": password})
    call("POST", "/Startup/Complete")
    token = call("POST", "/Users/AuthenticateByName", {"Username": "test", "Pw": password})["AccessToken"]
    settings = call("GET", "/System/Configuration")
    settings["LibraryMonitorDelay"] = 5
    call("POST", "/System/Configuration", settings)

    # A library the person already has, reading the same folder. It must survive untouched.
    query = urllib.parse.urlencode({"name": "Mine", "collectionType": "movies", "refreshLibrary": "false"})
    call("POST", f"/Library/VirtualFolders?{query}", {"LibraryOptions": {"PathInfos": [{"Path": str(media)}]}})
    mine = next(f for f in call("GET", "/Library/VirtualFolders") if f["Name"] == "Mine")

    call("POST", "/Repositories", [{"Name": "Smart Library", "Url": "http://host.docker.internal:18097/manifest.json", "Enabled": True}])
    call("POST", f"/Packages/Installed/Smart%20Library?assemblyGuid={PLUGIN_ID}")
    wait("package installed", lambda: any(p["Name"] == "Smart Library" for p in call("GET", "/Plugins")))
    subprocess.run(["docker", "restart", NAME], check=True, stdout=subprocess.DEVNULL)
    wait("plugin active after restarting", lambda: {p["Name"]: p["Status"] for p in call("GET", "/Plugins")}.get("Smart Library") == "Active")
    wait("plugin asks for the folder", status_is(True, "Informe a pasta"))

    page = call("GET", "/web/ConfigurationPage?name=Smart%20Library", raw=True).decode()
    check("settings page served", "SmartLibraryForm" in page)
    saved, token = token, ""
    try:
        call("GET", "/SmartLibrary/Status")
        check("endpoints need an administrator", False)
    except urllib.error.HTTPError as error:
        check("endpoints need an administrator", error.code == 401, error.code)
    token = saved

    preview = call("POST", "/SmartLibrary/Preview", {"SourcePath": str(media), "CustomFormats": ["{serie} Cap {episodio}"]})
    check("preview lists what would change", preview["Errors"] == [] and [
        (c["File"], c["Show"], c["Season"], c["Episode"]) for c in preview["Changes"]] == [(VIDEOS[-1], "Vale Dourado", 1, 45)], preview)
    preview = call("POST", "/SmartLibrary/Preview", {"SourcePath": str(media), "CustomFormats": ["{serie} {episodio}"]})
    check("preview refuses a generic format", len(preview["Errors"]) == 1, preview)
    preview = call("POST", "/SmartLibrary/Preview", {"SourcePath": f"{work}/drive", "CustomFormats": []})
    check("preview refuses a whole drive", len(preview["Errors"]) == 1, preview)
    check("nothing is created before saving", not view.exists())

    config = call("GET", f"/Plugins/{PLUGIN_ID}/Configuration")
    config.update(SourcePath=str(media), CustomFormats=["{serie} Cap {episodio}"])
    call("POST", f"/Plugins/{PLUGIN_ID}/Configuration", config)
    expect("saving creates the libraries and separates everything", BASE)
    folders = {f["Name"]: f for f in call("GET", "/Library/VirtualFolders")}
    check("libraries use the chosen names and language", {"Filmes", "Séries", "Mine"} == set(folders)
          and all(folders[n]["LibraryOptions"]["PreferredMetadataLanguage"] == "en" for n in ("Filmes", "Séries")), list(folders))
    status = call("GET", "/SmartLibrary/Status")
    check("status counts titles and lists ignored files", (status["Movies"], status["Shows"], status["Episodes"]) == (2, 2, 3) and status["Incomplete"] == [paused.name]
          and [i["File"] for i in status["Ignored"]] == ["console.iso"], status)
    check("the view holds only links and its notes", all(p.is_symlink() or p.is_dir() or p.name == "LEIA-ME.txt" for p in view.rglob("*")))
    check("the media folder is untouched", source_files() == original)

    movie = next(i for i in items() if i["Name"].startswith("Quiet River"))
    check("playback through the link is identical to the original",
          call("GET", f"/Videos/{movie['Id']}/stream?static=true", raw=True) == clip.read_bytes())
    episode = next(i for i in items() if i["Type"] == "Episode" and i.get("IndexNumber") == 2)
    streams = [s for source in episode["MediaSources"] for s in source["MediaStreams"] if s["Type"] == "Subtitle"]
    check("subtitle attached with its language", len(streams) == 1 and streams[0]["IsExternal"]
          and (streams[0].get("Language") or "").lower().startswith(("pt", "por")), streams)

    # A download: the file grows for a while before it is complete.
    data, target = clip.read_bytes(), media / "Harbor.Lights.S01E03.mkv"
    station = media / "Station 13 (1995)/Station 13 (1995).mkv"
    shutil.copyfile(long_clip, station)
    for part in range(1, 9):
        target.write_bytes(data[:len(data) * part // 8])
        time.sleep(5)
    check("a growing file is not added", summary() == sorted(BASE, key=str), summary())
    shutil.copyfile(clip, paused)
    grown = BASE + [("Episode", "Harbor Lights", 1, 4, False, 1)] + [("Episode", "Harbor Lights", 1, 3, False, 1)]
    expect("finished downloads are added without a scan", grown, 240)

    def station_runtime():
        ticks = next(i for i in items() if i["Name"].startswith("Station"))["MediaSources"][0].get("RunTimeTicks") or 0
        return True if ticks > 80_000_000 else ticks
    wait("a video that changed is analyzed again", station_runtime, 240)

    away = media.with_name("away")
    media.rename(away)
    call("POST", f"/Plugins/{PLUGIN_ID}/Configuration", call("GET", f"/Plugins/{PLUGIN_ID}/Configuration"))
    wait("an unplugged drive is noticed", status_is(False, "não está acessível"))
    check("nothing disappears meanwhile", summary() == sorted(grown, key=str) and not media.exists(), summary())
    away.rename(media)
    wait("it recovers by itself", status_is(True, "Tudo certo"))

    target.unlink()
    paused.unlink()
    expect("a deleted video leaves the library without a scan", BASE)

    # The server skips empty libraries, so the last show leaving and the first one arriving need their own check.
    shows = [p for p in media.iterdir() if p.name.startswith(("Harbor", "Vale"))]
    (work / "shows").mkdir()
    for show in shows:
        show.rename(work / "shows" / show.name)
    expect("the last show leaves the library", [i for i in BASE if i[0] == "Movie"])
    for show in shows:
        (work / "shows" / show.name).rename(show)
    expect("the first show enters an empty library", BASE)

    now = next(f for f in call("GET", "/Library/VirtualFolders") if f["Name"] == "Mine")
    check("the existing library was not changed", all(now[k] == mine[k] for k in ("Locations", "CollectionType", "LibraryOptions")))
except BaseException:
    subprocess.run(["docker", "logs", "--tail", "120", NAME])
    raise
finally:
    subprocess.run(["docker", "rm", "-f", NAME], stdout=subprocess.DEVNULL)
