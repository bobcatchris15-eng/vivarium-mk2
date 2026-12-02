import json
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "src" / "RenderClient" / "assets" / "photogrammetry"
CREDITS_PATH = ROOT / "src" / "RenderClient" / "assets" / "textures" / "CREDITS.md"
OUT_DIR.mkdir(parents=True, exist_ok=True)

HEADERS = {"User-Agent": "VivariumMk2AssetFetcher/1.0"}
ASSETS = [
    "rock_moss_set_01",
    "rock_moss_set_02",
    "sand_rocks_small_01",
    "coast_rocks_01",
    "namaqualand_boulder_02",
    "bark_debris_01",
    "root_cluster_01",
    "root_cluster_02",
    "dead_quiver_branch_01",
    "tree_stump_01",
    "dry_branches_medium_01",
    "moss_01",
]


def get_json(url: str) -> dict:
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=30) as resp:
        return json.loads(resp.read().decode("utf-8"))


def download_file(url: str, dest: Path) -> None:
    dest.parent.mkdir(parents=True, exist_ok=True)
    if dest.exists() and dest.stat().st_size > 256:
        return
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=60) as resp:
        dest.write_bytes(resp.read())
    print(f"  [downloaded] {dest.relative_to(OUT_DIR)} ({dest.stat().st_size // 1024} KB)")


def main():
    credit_lines = ["\n## CC0 3D Photogrammetry Models (Poly Haven)\n"]
    for aid in ASSETS:
        print(f"Fetching 1K glTF for '{aid}'...")
        files = get_json(f"https://api.polyhaven.com/files/{aid}")
        gltf_info = files["gltf"]["1k"]["gltf"]
        asset_dir = OUT_DIR / aid
        asset_dir.mkdir(parents=True, exist_ok=True)

        main_url = gltf_info["url"]
        main_name = main_url.split("/")[-1]
        download_file(main_url, asset_dir / main_name)

        for rel_path, inc_meta in gltf_info.get("include", {}).items():
            download_file(inc_meta["url"], asset_dir / rel_path)

        credit_lines.append(f"- **{aid}**: https://polyhaven.com/a/{aid} (CC0)")

    existing = CREDITS_PATH.read_text(encoding="utf-8") if CREDITS_PATH.exists() else ""
    base = existing.split("## CC0 3D Photogrammetry Models")[0].rstrip()
    CREDITS_PATH.write_text(base + "\n" + "\n".join(credit_lines) + "\n", encoding="utf-8")
    print("All Poly Haven CC0 3D models fetched.")


if __name__ == "__main__":
    main()
