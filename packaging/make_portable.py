"""Pack only explicit files; no private history, preferences, logs, or compiler outputs other than the app."""
import argparse, hashlib, zipfile
from pathlib import Path

p = argparse.ArgumentParser()
p.add_argument("--vendor", type=Path, required=True, help="empty staging directory populated by Prepare-Tools.ps1")
p.add_argument("--out", type=Path, required=True, help="new .zip file")
args = p.parse_args()
root = Path(__file__).resolve().parents[1]
files = {
    "DiskInfo.exe":root/"build/DiskInfo.exe",
    "README.md":root/"portable/README.md",
    "third-party/NOTICE.md":root/"third-party/NOTICE.md",
}
hashes = {
    "tools/smartctl.exe": ("bin/smartctl.exe","b5db94e5082c042be44994b7a4fa8f7b5c8e713b2ab1c9a560d8f7a7995ea27d"),
    "tools/drivedb.h": ("bin/drivedb.h","dd39c6a520d38895da61923fe26fe7c9c5eb3f42325f2e4477a06ed7a61966d0"),
    "third-party/COPYING.txt": ("doc/COPYING.txt","189b1af95d661151e054cea10c91b3d754e4de4d3fecfb074c1fb29476f7167b"),
    "third-party/README-smartmontools.txt": ("doc/README.txt","49c814dbd71bba397b2c8a3c7d624b8cc6169b5c5e188a0977a25c8208d1ef9a"),
    "third-party/smartctl.8.html": ("doc/smartctl.8.html","a4d4c50377b911bb3c3fe2cdffd1791cb7a6506ffd767e638fbcfe520e7c2837"),
    "third-party/smartmontools-7.5.tar.gz": ("smartmontools-7.5.tar.gz","690b83ca331378da9ea0d9d61008c4b22dde391387b9bbad7f29387f2595f76e"),
}
for target,(src,sha) in hashes.items():
    path=args.vendor/src
    if hashlib.sha256(path.read_bytes()).hexdigest()!=sha:
        raise ValueError(f"Unexpected file: {src}")
    files[target]=path
args.out.parent.mkdir(parents=True, exist_ok=True)
with zipfile.ZipFile(args.out,"x",zipfile.ZIP_DEFLATED,compresslevel=6) as z:
    for name,path in sorted(files.items()):
        info=zipfile.ZipInfo(name,(2025,1,1,0,0,0))
        info.external_attr=0o100644<<16
        z.writestr(info,path.read_bytes(),compress_type=zipfile.ZIP_DEFLATED,compresslevel=6)
print(f"{args.out.name}: {len(files)} files")
