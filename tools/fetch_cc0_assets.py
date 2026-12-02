import json
import os
import urllib.request
from pathlib import Path

OUT_DIR = Path(__file__).resolve().parent.parent / "src" / "RenderClient" / "assets" / "textures"
OUT_DIR.mkdir(parents=True, exist_ok=True)

HEADERS = {"User-Agent": "VivariumMk2AssetFetcher/1.0"}


def get_json(url: str) -> dict:
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=30) as resp:
        return json.loads(resp.read().decode("utf-8"))


def download_file(url: str, dest: Path) -> None:
    if dest.exists() and dest.stat().st_size > 1024:
        print(f"  [cached] {dest.name}")
        return
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=60) as resp:
        dest.write_bytes(resp.read())
    print(f"  [downloaded] {dest.name} ({dest.stat().st_size // 1024} KB)")


def pick_asset(assets: dict, preferred_ids: list[str], keywords: list[str]) -> str:
    for pid in preferred_ids:
        if pid in assets:
            return pid
    for aid, meta in assets.items():
        text = (aid + " " + " ".join(meta.get("categories", [])) + " " + " ".join(meta.get("tags", []))).lower()
        if all(k in text for k in keywords):
            return aid
    for aid, meta in assets.items():
        text = (aid + " " + " ".join(meta.get("categories", [])) + " " + " ".join(meta.get("tags", []))).lower()
        if any(k in text for k in keywords):
            return aid
    raise RuntimeError(f"No Poly Haven asset found for {keywords}")


def download_pbr_texture(asset_id: str, prefix: str) -> dict:
    files = get_json(f"https://api.polyhaven.com/files/{asset_id}")
    downloaded = []
    # Map Poly Haven channel names to our clean filenames
    channel_candidates = {
        "albedo": ["Diffuse", "col", "albedo"],
        "normal": ["nor_gl", "Normal"],
        "roughness": ["Rough", "roughness"],
    }
    for out_key, candidates in channel_candidates.items():
        for ch in candidates:
            if ch in files and "2k" in files[ch]:
                fmt_dict = files[ch]["2k"]
                ext = "jpg" if "jpg" in fmt_dict else ("png" if "png" in fmt_dict else next(iter(fmt_dict.keys())))
                url = fmt_dict[ext]["url"]
                dest = OUT_DIR / f"{prefix}_{out_key}.{ext}"
                download_file(url, dest)
                downloaded.append(dest.name)
                break
    return {"id": asset_id, "files": downloaded}


def main():
    print("Querying Poly Haven CC0 texture catalog...")
    textures = get_json("https://api.polyhaven.com/assets?t=textures")
    hdris = get_json("https://api.polyhaven.com/assets?t=hdris")

    targets = [
        ("bark", ["bark_brown_02", "bark_willow_02", "tree_bark_01"], ["bark"]),
        ("humus", ["forest_floor_02", "mud_forest", "brown_mud_leaves_01", "forest_ground_01"], ["forest", "mud"]),
        ("rock", ["river_pebbles_01", "rock_face_03", "aerial_rocks_02"], ["rock"]),
        ("moss", ["moss_01", "mossy_rock", "forest_moss"], ["moss"]),
    ]

    credits = ["# CC0 Photogrammetry Credits (Poly Haven)\n"]
    for prefix, pref_ids, kws in targets:
        aid = pick_asset(textures, pref_ids, kws)
        print(f"Selected '{aid}' for {prefix}...")
        info = download_pbr_texture(aid, prefix)
        credits.append(f"- **{prefix}** (`{aid}`): https://polyhaven.com/a/{aid} (CC0) — {', '.join(info['files'])}")

    hdri_id = pick_asset(hdris, ["forest_slope", "kiara_1_dawn", "studio_small_09"], ["forest"])
    print(f"Selected HDRI '{hdri_id}'...")
    hdri_files = get_json(f"https://api.polyhaven.com/files/{hdri_id}")
    if "hdri" in hdri_files and "1k" in hdri_files["hdri"]:
        fmt = "hdr" if "hdr" in hdri_files["hdri"]["1k"] else "exr"
        url = hdri_files["hdri"]["1k"][fmt]["url"]
        dest = OUT_DIR / f"env_studio.{fmt}"
        download_file(url, dest)
        credits.append(f"- **env_studio** (`{hdri_id}`): https://polyhaven.com/a/{hdri_id} (CC0) — {dest.name}")

    (OUT_DIR / "CREDITS.md").write_text("\n".join(credits) + "\n", encoding="utf-8")
    print("Done fetching CC0 Poly Haven assets.")


if __name__ == "__main__":
    main()
