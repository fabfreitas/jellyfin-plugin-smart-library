"""Checks the organized view and the plugin against a real Jellyfin server running in Docker.

Usage: run.py <docker image> <folder with the built plugin> <ViewTool.dll>
"""
import json
import pathlib
import secrets
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request

IMAGE, PLUGIN, TOOL = sys.argv[1], pathlib.Path(sys.argv[2]), sys.argv[3]
URL = "http://127.0.0.1:18096"
NAME = "smart-library-test"
FORMAT = "{serie} Cap {episodio}"
VIDEOS = [
    "Quiet.River.1984.1080p-OTHER.mkv",
    "copy/quiet.river.1984.720p.mkv",
    "Station 13 (1995)/Station 13 (1995).mkv",
    "Harbor Lights (2024)/Season 01/Harbor.Lights.S01E01.1080p.mkv",
    "Harbor.Lights.S01E02.720p.mkv",
    "Harbor.Lights.S01E02.2160p.mkv",
    "Vale.Dourado.Cap.045.720p.mkv",
]
token = ""


def call(method, path, body=None, raw=False):
    auth = f'MediaBrowser Client="test", Device="test", DeviceId="test", Version="1"' + (f', Token="{token}"' if token else "")
    request = urllib.request.Request(
        URL + path,
        method=method,
        data=None if body is None else json.dumps(body).encode(),
        headers={"Authorization": auth, "Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=30) as response:
        data = response.read()
    return data if raw else json.loads(data) if data else None


def wait(what, check, seconds=120):
    deadline, last = time.time() + seconds, None
    while time.time() < deadline:
        try:
            last = check()
            if last is True:
                print("ok:", what, flush=True)
                return
        except (urllib.error.URLError, OSError, ValueError) as error:
            last = error
        time.sleep(2)
    sys.exit(f"FAILED: {what}\nlast state: {last}")


def items():
    found = call("GET", "/Items?recursive=true&includeItemTypes=Movie,Series,Episode&fields=Path,MediaSources")["Items"]
    return sorted(
        (i["Type"], i.get("SeriesName") or i["Name"], i.get("ParentIndexNumber") or 0, i.get("IndexNumber") or 0, i["Type"] != "Episode" and i.get("ProductionYear"), len(i.get("MediaSources") or []))
        for i in found), found


def expect(what, wanted):
    wait(what, lambda: (lambda got: True if got == sorted(wanted) else got)(items()[0]))


work = pathlib.Path(tempfile.mkdtemp(prefix="smart-library-"))
media, view, config = work / "drive/media", work / "drive/.view", work / "config"


def organize():
    subprocess.run(["dotnet", TOOL, media, view, work / "links.json", FORMAT], check=True)


clip = work / "clip.mkv"
subprocess.run(
    ["ffmpeg", "-v", "error", "-f", "lavfi", "-i", "testsrc=duration=2:size=320x180:rate=10", "-c:v", "libx264", clip],
    check=True)
for video in VIDEOS:
    (media / video).parent.mkdir(parents=True, exist_ok=True)
    shutil.copy(clip, media / video)
(media / "Harbor.Lights.S01E02.720p.pt-BR.srt").write_text("1\n00:00:00,000 --> 00:00:01,000\nOi\n", encoding="utf-8")
organize()

target = config / "plugins/Smart Library"
target.mkdir(parents=True)
shutil.copy(PLUGIN / "Jellyfin.Plugin.SmartLibrary.dll", target)

subprocess.run(
    ["docker", "run", "-d", "--name", NAME, "-p", "127.0.0.1:18096:8096",
     "-v", f"{config}:/config", "-v", f"{work}/drive:{work}/drive", IMAGE],
    check=True)
try:
    wait("server started", lambda: call("GET", "/Startup/User") is not None)
    password = secrets.token_hex(12)
    call("POST", "/Startup/Configuration", {"UICulture": "en-US", "MetadataCountryCode": "US", "PreferredMetadataLanguage": "en"})
    call("POST", "/Startup/User", {"Name": "test", "Password": password})
    call("POST", "/Startup/Complete")
    token = call("POST", "/Users/AuthenticateByName", {"Username": "test", "Pw": password})["AccessToken"]

    plugins = {p["Name"]: p["Status"] for p in call("GET", "/Plugins")}
    if plugins.get("Smart Library") != "Active":
        sys.exit(f"FAILED: plugin not active: {plugins}")
    print("ok: plugin active")

    for name, kind, folder in (("Filmes", "movies", "Filmes"), ("Series", "tvshows", "Series")):
        types = ["Movie", "Series", "Season", "Episode"]
        query = urllib.parse.urlencode({"name": name, "collectionType": kind, "refreshLibrary": "false"})
        call("POST", f"/Library/VirtualFolders?{query}", {"LibraryOptions": {
            "Enabled": True,
            "PathInfos": [{"Path": str(view / folder)}],
            "TypeOptions": [{"Type": t, "MetadataFetchers": [], "ImageFetchers": []} for t in types]}})
    call("POST", "/Library/Refresh")

    base = [
        ("Movie", "Quiet River (1984)", 0, 0, 1984, 2),
        ("Series", "Harbor Lights", 0, 0, 2024, 0),
        ("Episode", "Harbor Lights", 1, 1, False, 1),
        ("Episode", "Harbor Lights", 1, 2, False, 2),
        ("Series", "Vale Dourado", 0, 0, None, 0),
        ("Episode", "Vale Dourado", 1, 45, False, 1),
    ]
    expect("movies and shows separated, copies merged as versions", base + [("Movie", "Station 13 (1995)", 0, 0, 1995, 1)])

    movie = next(i for i in items()[1] if i["Name"].startswith("Quiet River"))
    if call("GET", f"/Videos/{movie['Id']}/stream?static=true", raw=True) != clip.read_bytes():
        sys.exit("FAILED: the stream differs from the original file")
    print("ok: playback through the link is identical to the original")

    episode = next(i for i in items()[1] if i["Type"] == "Episode" and i.get("IndexNumber") == 2)
    streams = [s for source in episode["MediaSources"] for s in source["MediaStreams"] if s["Type"] == "Subtitle"]
    if len(streams) != 1 or not streams[0]["IsExternal"] or not (streams[0].get("Language") or "").lower().startswith(("pt", "por")):
        sys.exit(f"FAILED: subtitle not attached: {streams}")
    print("ok: subtitle attached with its language")

    shutil.rmtree(media / "Station 13 (1995)")
    organize()
    call("POST", "/Library/Refresh")
    expect("a deleted video leaves the library", base)
except BaseException:
    subprocess.run(["docker", "logs", "--tail", "80", NAME])
    raise
finally:
    subprocess.run(["docker", "rm", "-f", NAME], stdout=subprocess.DEVNULL)
