"""Generate explicit uninstall instructions. Preserve unrelated files."""
from pathlib import Path

root = Path(__file__).resolve().parents[1] / "artifacts"
publish = root / "publish"
assert (publish / "EyeHealthcare.App.exe").is_file()
with (root / "remove.nsh").open("w", encoding="utf-8-sig") as output:
    for path in sorted(publish.rglob("*"), reverse=True):
        action = "RMDir" if path.is_dir() else "Delete"
        relative = str(path.relative_to(publish)).replace("/", "\\")
        print(f'{action} "$INSTDIR\\{relative}"', file=output)
