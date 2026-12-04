"""Deprecated Wave 1 entrypoint — forwards to unified tools/build_all_species_blender.py
so Wave 1 flora always export linear FLOAT_COLOR COLOR_0 attributes and stage2_v0..v2 variants."""

from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import build_all_species_blender as unified  # noqa: E402


WAVE1_BUILDERS = unified.FLORA_BUILDERS[:7]


def main():
    for fn in WAVE1_BUILDERS:
        fn(1, 0)
        for v in (0, 1, 2):
            fn(2, v)
    print(f"[build_wave1_blender] Built {len(WAVE1_BUILDERS)} Wave 1 flora via unified build_all_species_blender.py.")


if __name__ == "__main__":
    main()
