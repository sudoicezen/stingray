#!/usr/bin/env python3
"""Adds a Stingray Server version to manifest.json, the Jellyfin plugin catalogue served from this repository.

Usage: update-manifest.py VERSION ZIP URL [CHANGELOG_FILE]
  VERSION  the plugin version, such as 0.20.0.0
  ZIP      the StingrayServer.zip file (for its MD5 checksum)
  URL      where Jellyfin downloads that zip (the GitHub release asset)
Newest version first; a version already listed is replaced. Run from the repository root.
"""
import datetime
import hashlib
import json
import os
import sys

GUID = "7c0c6a1e-52a4-4d0b-9a43-6f3b0d6f5c1d"
TARGET_ABI = "12.0.0.0"  # Jellyfin 12.x


def key(version):
    return tuple(int(p) for p in version.split("."))


def main():
    version, zip_path, url = sys.argv[1], sys.argv[2], sys.argv[3]
    changelog = open(sys.argv[4]).read().strip() if len(sys.argv) > 4 else ""
    if len(version.split(".")) == 3:
        version += ".0"
    path = "manifest.json"
    manifest = json.load(open(path)) if os.path.exists(path) else []
    package = next((p for p in manifest if p.get("guid") == GUID), None)
    if package is None:
        package = {"guid": GUID, "versions": []}
        manifest.append(package)
    package.update({
        "name": "Stingray Server",
        "description": "The server side of Stingray, a Kodi-style Jellyfin app for Roku: shared live channels, Multiview, "
                       "Immich albums, Seerr requests, phone remote, updates for the TVs and more. Stingray works without it.",
        "overview": "The server side of the Stingray Roku app",
        "owner": "sudoicezen",
        "category": "General",
        "imageUrl": "https://raw.githubusercontent.com/sudoicezen/stingray/stingray/images/channel-poster_fhd_stingray.png",
    })
    entry = {
        "version": version,
        "changelog": changelog,
        "targetAbi": TARGET_ABI,
        "sourceUrl": url,
        "checksum": hashlib.md5(open(zip_path, "rb").read()).hexdigest(),
        "timestamp": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
    }
    package["versions"] = [v for v in package["versions"] if v["version"] != version] + [entry]
    package["versions"].sort(key=lambda v: key(v["version"]), reverse=True)
    with open(path, "w") as f:
        json.dump(manifest, f, indent=2)
        f.write("\n")
    print(f"manifest.json: Stingray Server {version} -> {url}")


if __name__ == "__main__":
    main()
