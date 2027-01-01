"""Builds the plugin package and the repository manifest that Jellyfin installs from.

Usage: package.py <plugin dll> <output folder> <base url of the files>
"""
import datetime
import hashlib
import json
import pathlib
import sys
import xml.etree.ElementTree
import zipfile

dll, output, base = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]), sys.argv[3].rstrip("/")
props = xml.etree.ElementTree.parse(pathlib.Path(__file__).parent.parent / "Directory.Build.props")
version = props.findtext(".//Version")
server = props.findtext(".//JellyfinVersion")

output.mkdir(parents=True, exist_ok=True)
package = output / f"smart-library_{version}.zip"
with zipfile.ZipFile(package, "w", zipfile.ZIP_DEFLATED) as archive:
    archive.write(dll, dll.name)

(output / "manifest.json").write_text(json.dumps([{
    "guid": "6f0c2a52-58c1-4c1e-9f0b-7d6a4f3f2b19",
    "name": "Smart Library",
    "overview": "Separa filmes e séries de uma única pasta",
    "description": "Aponte uma pasta com filmes e séries misturados. O plugin separa tudo com atalhos, sem mover, renomear nem copiar os arquivos.",
    "owner": "fabfreitas",
    "category": "Library",
    "versions": [{
        "version": version,
        "changelog": f"https://github.com/fabfreitas/jellyfin-plugin-smart-library/releases/tag/v{version}",
        "targetAbi": f"{server}.0",
        "sourceUrl": f"{base}/{package.name}",
        # MD5 is what Jellyfin checks the download against.
        "checksum": hashlib.md5(package.read_bytes()).hexdigest(),
        "timestamp": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
    }],
}], ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print(version)
