"""Checks the duration rule and the original synopsis against the real TMDb, in a Jellyfin server running in Docker.

Usage: metadata.py <docker image> <plugin dll>
"""
import json
import os
import pathlib
import secrets
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request

IMAGE, DLL = sys.argv[1], sys.argv[2]
URL = "http://127.0.0.1:18096"
NAME = "smart-library-metadata-test"
PLUGIN_ID = "6f0c2a52-58c1-4c1e-9f0b-7d6a4f3f2b19"
# Name of the file, its duration and the film it must be.
FILMS = {
    "Monstro (2023)": (7600, "1050035"),  # no title matches: only the duration tells
    "Amadeus (1984)": (10820, "279"),  # a longer cut with the exact title stays as it is
    "O Monstro (2017)": (20, "1505688"),  # its synopsis only exists in Portuguese
}
token = ""


def call(method, path, body=None):
    auth = 'MediaBrowser Client="test", Device="test", DeviceId="test", Version="1"' + (f', Token="{token}"' if token else "")
    request = urllib.request.Request(
        URL + path, method=method, data=None if body is None else json.dumps(body).encode(),
        headers={"Authorization": auth, "Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=30) as response:
        data = response.read()
    return json.loads(data) if data else None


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
    sys.exit(f"FAILED: {what}\nlast state: {last}")


work = pathlib.Path(tempfile.mkdtemp(prefix="smart-library-"))
media, plugin = work / "drive/media", work / "Smart Library_1.0.0.0"
media.mkdir(parents=True)
plugin.mkdir()
shutil.copy(DLL, plugin)
for name, (seconds, _) in FILMS.items():
    clip = media / f"{name}.mkv"
    subprocess.run(
        ["ffmpeg", "-v", "error", "-f", "lavfi", "-i", f"testsrc=duration={seconds}:size=160x90:rate=1/20",
         "-c:v", "libx264", "-preset", "ultrafast", clip], check=True)
    os.utime(clip, (time.time() - 3600,) * 2)


def films():
    found = call("GET", "/Items?recursive=true&includeItemTypes=Movie&fields=Path,Overview,ProviderIds")["Items"]
    return {pathlib.PurePath(i["Path"]).parent.name: i for i in found}


def identified():
    got = {name: i["ProviderIds"].get("Tmdb") for name, i in films().items()}
    return True if got == {name: film for name, (_, film) in FILMS.items()} else got


subprocess.run(["docker", "create", "--name", NAME, "-p", "127.0.0.1:18096:8096", "-v", f"{work}/drive:{work}/drive", IMAGE], check=True)
try:
    subprocess.run(["docker", "cp", plugin, f"{NAME}:/config/plugins/"], check=False)
    subprocess.run(["docker", "start", NAME], check=True)
    wait("server started", lambda: call("GET", "/Startup/User") is not None)
    password = secrets.token_hex(12)
    call("POST", "/Startup/Configuration", {"UICulture": "en-US", "MetadataCountryCode": "US", "PreferredMetadataLanguage": "en"})
    call("POST", "/Startup/User", {"Name": "test", "Password": password})
    call("POST", "/Startup/Complete")
    token = call("POST", "/Users/AuthenticateByName", {"Username": "test", "Pw": password})["AccessToken"]
    config = call("GET", f"/Plugins/{PLUGIN_ID}/Configuration")
    config["SourcePath"] = str(media)
    call("POST", f"/Plugins/{PLUGIN_ID}/Configuration", config)
    wait("every film is the right one", identified)
    wait("the original synopsis is used when there is none in English", lambda: bool(films()["O Monstro (2017)"].get("Overview")), 60)
    wait("the server's TMDb client can be used", lambda: call("GET", "/SmartLibrary/Status")["Message"] == "Tudo certo.", 10)
except BaseException:
    subprocess.run(["docker", "logs", "--tail", "120", NAME])
    raise
finally:
    subprocess.run(["docker", "rm", "-f", NAME], stdout=subprocess.DEVNULL)
