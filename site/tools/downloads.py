"""Packs the files people can download. Run it after changing anything in downloads-src or examples."""
import zipfile
from pathlib import Path

here = Path(__file__).parent.parent
out = here / "public/downloads"
out.mkdir(parents=True, exist_ok=True)


def pack(name, folder, inside=""):
    with zipfile.ZipFile(out / name, "w", zipfile.ZIP_DEFLATED) as z:
        for file in sorted(folder.rglob("*")):
            if file.is_file():
                # A fixed date, so packing again without a change gives the same file.
                entry = zipfile.ZipInfo(inside + file.relative_to(folder).as_posix(), (2026, 1, 1, 0, 0, 0))
                entry.compress_type = zipfile.ZIP_DEFLATED
                z.writestr(entry, file.read_bytes())


pack("my-first-theme.zip", here / "downloads-src/my-first-theme")
pack("my-first-theme.lumenskin", here / "downloads-src/my-first-theme")
pack("misty-forest.lumenskin", here / "downloads-src/misty-forest")
pack("Lumen.MyBrand.zip", here / "examples/Lumen.MyBrand", "Lumen.MyBrand/")
