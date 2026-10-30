"""Builds the release zip for Bone Weight Smoother.

    python make_release_zip.py [--out DIR]

Layout of the zip (entry names always use forward slashes):

    BoneWeightSmoother/VNyanBoneWeightSmoother.dll
    BoneWeightSmoother/BoneWeightSmoother.vnobj
    install.bat
    install.ps1
    README.md
    LICENSE

The plugin files are taken from dist/ and the version from the VERSION constant in
BoneWeightSmootherWindow.cs. The zip is written to DIR (default: release/ next to this script)
as VNyan-Bone-Weight-Smoother-v<version>.zip.
"""
import argparse
import hashlib
import os
import re
import sys
import zipfile

REPO_NAME = "VNyan-Bone-Weight-Smoother"
PLUGIN_FOLDER = "BoneWeightSmoother"
PAYLOAD = ["VNyanBoneWeightSmoother.dll", "BoneWeightSmoother.vnobj"]
TOP_LEVEL = ["install.bat", "install.ps1", "README.md", "LICENSE"]
DASHES = (chr(0x2013), chr(0x2014))  # en dash, em dash

HERE = os.path.dirname(os.path.abspath(__file__))


def read_version():
    with open(os.path.join(HERE, "BoneWeightSmootherWindow.cs"), encoding="utf-8") as f:
        m = re.search(r'VERSION\s*=\s*"v?([0-9][0-9.]*)"', f.read())
    if not m:
        sys.exit("VERSION constant not found in BoneWeightSmootherWindow.cs")
    return m.group(1)


def md5(path):
    with open(path, "rb") as f:
        return hashlib.md5(f.read()).hexdigest()


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--out", default=os.path.join(HERE, "release"), help="output folder")
    args = ap.parse_args()

    version = read_version()
    entries = []  # (source path, entry name)
    for name in PAYLOAD:
        entries.append((os.path.join(HERE, "dist", name), PLUGIN_FOLDER + "/" + name))
    for name in TOP_LEVEL:
        entries.append((os.path.join(HERE, name), name))

    for src, _ in entries:
        if not os.path.isfile(src):
            sys.exit("missing: " + src)
    # text files that ship must not carry en or em dashes; install.ps1 must stay pure ASCII
    for src, name in entries:
        if name.endswith((".bat", ".ps1", ".md")) or name == "LICENSE":
            with open(src, "rb") as f:
                data = f.read()
            text = data.decode("utf-8")
            if any(d in text for d in DASHES):
                sys.exit("dash character found in " + name)
            if name.endswith(".ps1") and any(b > 127 for b in data):
                sys.exit("non-ASCII byte found in " + name)

    os.makedirs(args.out, exist_ok=True)
    zip_path = os.path.join(args.out, "%s-v%s.zip" % (REPO_NAME, version))
    if os.path.exists(zip_path):
        os.remove(zip_path)
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        for src, name in entries:
            z.write(src, name.replace("\\", "/"))

    print("wrote " + zip_path)
    with zipfile.ZipFile(zip_path) as z:
        for info in z.infolist():
            print("  %-48s %8d" % (info.filename, info.file_size))
    for src, name in entries[:len(PAYLOAD)]:
        print("  md5 %s  %s" % (md5(src), name))


if __name__ == "__main__":
    main()
