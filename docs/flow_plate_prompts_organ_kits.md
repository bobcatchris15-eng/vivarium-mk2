# Vivarium Mk 2 — Flow Agent Texture Plate & Organ Reference Prompt Pack

**Pipeline Target:** `tools/process_wave1_plates.py` -> `src/RenderClient/assets/species/<species_id>/` (`albedo.png`, `normal.png`, `orm_thickness.png`, `stem_*.png`, `secondary_*.png`)  
**Aesthetic Direction:** Near-photorealistic, tactile, slightly uncanny fictional botany grounded in real ecological adaptations. Utilitarian, lumpy, fibrous, waxy, or dusty—**never cute, cartoon, neon, or fantasy-glowing**.

---

## 0. Technical Framing Rules (Matched 1:1 to `process_wave1_plates.py`)

Feed these global rules to the Flow agent before running the batch:

1. **Cutout Plates (Leaves, Fronds, Specialized Organs — keyed by `key_and_crop_organ`):**
   - **Background:** Solid, uniform, completely flat neutral mid-gray (`#808080`, zero color cast, zero vignette, zero drop shadow). `process_wave1_plates.py` samples the 4 corners and keys out low-chroma neutral gray (`chroma < 0.052`).
   - **Orientation:** Flat orthogonal specimen scan (straight top-down, zero perspective tilt). Petiole/attachment base centered at the **bottom edge**, distal tip pointing **straight up**. Leave ~6–10% neutral gray margin on all 4 sides so nothing is clipped.
   - **Lighting:** Perfectly even, diffuse overcast light-table illumination (no directional key light or harsh specular blowouts) so luminance cleanly encodes micro-relief for Sobel normal map extraction.
2. **Tileable Plates (Stems, Pseudostems, Bark, Caudex, Succulent Skin — processed by `make_seamless_square`):**
   - **Framing:** 1:1 square, flat orthogonal macro photograph filling **100% of the frame edge-to-edge** (no background, no vignette, no depth-of-field blur at edges).
   - **Lighting:** Completely flat diffuse overcast light so toroidal edge-blending stays seamless without brightness seams.

---

## Part A — Tileable Stem, Pseudostem, Caudex & Bark Plates (1:1 Edge-to-Edge Macro)

### 1. Fibrous Leaf-Sheath Pseudostem (`bellows_frond_cycad`, `silt_umbrella_fern`, palm/tree-fern crowns)
- **Ground Reference:** [Royal Palm Leaf Sheath (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Royal_Palm_Leaf_Sheath.jpg)
- **Flow Prompt:**
  > Seamless 1:1 orthogonal macro texture plate filling the entire frame edge-to-edge: overlapping fibrous botanical leaf-base sheaths forming a dark olive-brown pseudostem trunk, matted hair-like vascular fibers, weathered stepped collar scars, fine vertical striations, slight damp lichen flecks, completely flat diffuse overcast lighting, zero perspective distortion, zero depth-of-field blur, photorealistic botanical surface scan.

### 2. Fissured Corky Pachycaul Caudex (`tank_cradle_rosette`, `pebble_toe_succulent`, arid tuber crowns)
- **Ground Reference:** [Dioscorea elephantipes Caudex (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Testudinaria_elephantipes_montana3.jpg)
- **Flow Prompt:**
  > Seamless 1:1 orthogonal macro texture plate filling the entire frame edge-to-edge: deeply fissured, corky polygonal plates of an ancient water-storing pachycaul caudex bark, muted ash-umber and dusty ochre ridges with dark recessed crevices, dry gritty matte cork micro-texture, subtle mineral crust in cracks, completely flat diffuse overcast lighting, no harsh shadows, no edge blur, photorealistic botanical texture scan.

### 3. Lenticel-Speckled Mossy Woody Bark (`bladder_gourd_shrub`, `sponge_gall_elderbrush`, `tiered_pagoda_dogwood`, `StemMeshBuilder` shrubs)
- **Ground Reference:** [Ganoderma & Beech Bark Texture (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Conks_(8931867138).jpg)
- **Flow Prompt:**
  > Seamless 1:1 orthogonal macro texture plate filling the entire frame edge-to-edge: weathered woodland shrub bark with horizontal corky lenticel bumps, longitudinal shallow fissures, muted charcoal-taupe and warm walnut undertones, sparse olive-green damp algae and pale crustose lichen speckles, completely flat diffuse overcast lighting, zero directional shadows, sharp focus corner-to-corner, photorealistic PBR albedo scan.

### 4. Segmented Knuckle-Cane Culm (`knuckle_cane_reed`, `bell_rung_cane_horsetail`)
- **Ground Reference:** [Leaf Veins & Vascular Striations Gallery (Wikimedia Commons)](https://commons.wikimedia.org/wiki/Category:Leaf_veins)
- **Flow Prompt:**
  > Seamless 1:1 orthogonal macro texture plate filling the entire frame edge-to-edge: vertical ribbed silica-rich reed culm epidermis, fine parallel longitudinal grooves, muted sage-olive and bruised bronze-brown internode bands with a subtle pale waxy powdery bloom, tiny dark stomatal pores, completely flat diffuse overcast lighting, zero perspective distortion, sharp corner-to-corner botanical texture scan.

### 5. Pale Spongy Fungal Stipe (`lattice_veil_stinkhorn`, `pitcher_cowl_fungus`)
- **Ground Reference:** [Phallus indusiatus Stipe & Veil (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Phallus_indusiatus_83435607.jpg)
- **Flow Prompt:**
  > Seamless 1:1 orthogonal macro texture plate filling the entire frame edge-to-edge: porous, spongy cellular fungal stipe skin, tiny irregular sunken foam-like pits and damp translucent bone-ivory ridges, faint warm grey-ochre bruising, subtle moist sheen without blown highlights, completely flat diffuse overcast lighting, sharp focus edge-to-edge, photorealistic mycological macro scan.

### 6. Translucent Windowed Succulent Epidermis (`pebble_toe_succulent`, `ruby_bead_stonecrop_mat`, `flint_dagger_rosette`)
- **Ground Reference:** [Dissected Lithops Window Leaves (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Dissected_Lithops_0133_(3137859955).jpg) | [Succulents Gallery (Wikimedia Commons)](https://commons.wikimedia.org/wiki/Category:Succulents)
- **Flow Prompt:**
  > Seamless 1:1 orthogonal macro texture plate filling the entire frame edge-to-edge: thick fleshy desert succulent leaf skin, mottled slate-olive and muted russet-plum coloration with cloudy semi-translucent epidermal window patches, tiny sunken stomata dots, subtle chalky pruinose wax bloom, completely flat diffuse overcast lighting, sharp corner-to-corner macro scan.

---

## Part B — Isolated Organ, Leaf & Frond Cutout Plates (On Flat Neutral `#808080` Gray)

### 7. Pinnate Fern Frond with Raised Rust-Brown Sori (`silt_umbrella_fern`, `hook_comb_velvet_fern`, `shuttlecock_plume_fern`)
- **Ground Reference:** [Fern Sori Pattern (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Fern_sori_pattern.jpg) | [Polypodium Fern Sori (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Fern_Sori.JPG)
- **Flow Prompt:**
  > Orthogonal flat-lay botanical specimen scan on a completely solid, uniform neutral mid-gray (#808080) background with zero cast shadows: a single symmetrical bipinnate woodland fern frond pointing straight up, petiole base centered at the bottom, slightly serrated mossy-green pinnae studded with neat rows of tiny raised rust-brown and ochre spore sori bumps along the veins, subtle natural mottling and aged brown micro-flecks at margins, even diffuse light-table illumination, crisp edges, 8% gray border around specimen.

### 8. Deeply Corrugated Waxy Gutter / Cistern Leaf with Drip-Tip (`ribbed_drum_hosta`, `tank_cradle_rosette`, `pelt_shield_forb`)
- **Ground Reference:** [Leaf Veins & Aroid Venation Gallery (Wikimedia Commons)](https://commons.wikimedia.org/wiki/Category:Leaf_veins)
- **Flow Prompt:**
  > Orthogonal flat-lay botanical specimen scan on a completely solid, uniform neutral mid-gray (#808080) background with zero cast shadows: a single broad heart-shaped understory shade leaf pointing straight up with a long attenuated rain-shedding drip-tip at the top and stout petiole stub at bottom center, deep pleated corrugated parallel veins, muted forest-jade and dark olive-emerald lamina with subtle silvery-green vein marbling and tiny natural insect nibbles, waxy matte cuticle, even diffuse light-table lighting, crisp silhouette.

### 9. Asymmetric Climbing Leaf with Coiling Tendril & Adhesive Pad (`thigmotropic_resin_strangler`, `wire_stitch_runner`, `siphon_bulb_air_vine`)
- **Ground Reference:** [Plant Tendrils Gallery (Wikimedia Commons)](https://commons.wikimedia.org/wiki/Category:Tendrils)
- **Flow Prompt:**
  > Orthogonal flat-lay botanical specimen scan on a completely solid, uniform neutral mid-gray (#808080) background with zero cast shadows: a single slightly asymmetrical leathery climbing vine leaf pointing straight up, dark glossy olive-bronze upper surface with pale sunken reticulate veins and reddish-brown petiole base, paired with a wiry dark-brown corkscrewing tendril emerging from the lower petiole ending in a tiny flattened calloused adhesive disc, even diffuse light-table lighting, crisp edges, zero shadows.

### 10. Matte Notched Nitrogen-Fixing Trifoliate Leaflet (`jade_shamrock_sorrel_mat`, `copper_rim_pennywort_mat`)
- **Ground Reference:** [Leaf Veins Macro Gallery (Wikimedia Commons)](https://commons.wikimedia.org/wiki/Category:Leaf_veins)
- **Flow Prompt:**
  > Orthogonal flat-lay botanical specimen scan on a completely solid, uniform neutral mid-gray (#808080) background with zero cast shadows: a single compact trifoliate woodland groundcover leaf cluster (three heart-notched obcordate leaflets radiating cleanly from a tiny central petiole point), velvety matte jade-olive with a faint dusty burgundy chevron marking near the leaflet bases, microscopic fine trichome fuzz on margins, even diffuse light-table lighting, zero cast shadows.

### 11. Pitted Honeycomb Stinkhorn Cap & Coral-Ochre Lacy Veil (`lattice_veil_stinkhorn`)
- **Ground Reference:** [Phallus indusiatus (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Phallus_indusiatus_83435607.jpg) | [Phallus indusiatus Gallery (Wikimedia Commons)](https://commons.wikimedia.org/wiki/Category:Phallus_indusiatus)
- **Flow Prompt:**
  > Orthogonal flat-lay mycological specimen plate on a completely solid, uniform neutral mid-gray (#808080) background with zero cast shadows: isolated pitted honeycomb conical stinkhorn cap coated in dark olive-umber mucilaginous gleba above a delicate, irregular polygonal lattice indusium net skirt in muted fleshy salmon-ochre and dusty terracotta (organic, slightly damp and utilitarian—never neon pink), even diffuse light-table lighting, crisp silhouette, zero shadows.

### 12. Hooded Ribbed Pitcher Urn with Glossy Peristome (`pitcher_cowl_fungus`, `goblet_snare_rush`)
- **Ground Reference:** [Nepenthes northiana Peristome (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Nepenthes_northiana_pitcher_peristome.jpg) | [Nepenthes Upper Pitcher (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Nepenthes_macrovulgaris_upper_pt.jpg)
- **Flow Prompt:**
  > Orthogonal flat-lay botanical specimen scan on a completely solid, uniform neutral mid-gray (#808080) background with zero cast shadows: a single upright tubular pitcher trap urn pointing straight up, attachment tendril at bottom center, mottled olive-chartreuse and bruised maroon-brown speckled body with two subtle longitudinal fringed wings, finely ribbed waxy maroon-bronze peristome lip collar, and an overhanging veined operculum hood lid, even diffuse light-table lighting, zero cast shadows.

### 13. Lumpy Corky Woody Gall / Resin Bladder (`bladder_gourd_shrub`, `sponge_gall_elderbrush`, `siphon_bulb_air_vine`)
- **Ground Reference:** [Oak Gall Cynips quercusfolii (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Cynips_quercusfolii_02.JPG) | [Oak Galls Gallery (Wikimedia Commons)](https://commons.wikimedia.org/wiki/Category:Galls_on_Quercus)
- **Flow Prompt:**
  > Orthogonal flat-lay botanical specimen scan on a completely solid, uniform neutral mid-gray (#808080) background with zero cast shadows: a single lumpy, slightly asymmetrical corky woody plant gall seated in a pinched scaly brown calyx cup at the bottom, matte tan-ochre and weathered russet surface speckled with dark lenticel warts and tiny dried amber resin beads, uncanny organic botanical specimen (not a smooth fruit), even diffuse light-table lighting, zero shadows.

### 14. Concentric-Ringed Woody Shelf Conk Bracket (`chalk_plate_shelf_cluster`)
- **Ground Reference:** [Ganoderma Shelf Conks (Wikimedia Commons)](https://commons.wikimedia.org/wiki/File:Conks_(8931867138).jpg) | [Bracket Fungi Gallery (Wikimedia Commons)](https://commons.wikimedia.org/wiki/Category:Bracket_fungi)
- **Flow Prompt:**
  > Orthogonal top-down flat-lay mycological specimen scan on a completely solid, uniform neutral mid-gray (#808080) background with zero cast shadows: a single fan-shaped woody bracket polypore conk with flat bark-attachment edge at the bottom and ruffled undulating outer rim at the top, weathered concentric growth rings in dusty chalk-grey, muted umber, and dark charcoal crust with a pale creamy-ochre growing margin and tiny moss specks near the base, even diffuse light-table lighting, zero cast shadows.

---

## Batch Processing Note for `tools/process_wave1_plates.py`
- Drop Part A outputs into `src/RenderClient/assets/flow_plates/organ_kits/tileable/` and run through `process_tileable(...)` (outputs `stem_albedo.png`, `stem_normal.png`, `stem_roughness.png` or `albedo.png` for tileable caudex/succulent kits).
- Drop Part B outputs into `src/RenderClient/assets/flow_plates/organ_kits/cutouts/` and run through `key_and_crop_organ(...)` (auto-keys `#808080` gray, crops tightly, outputs `albedo_alpha.png`, `normal.png`, `orm_thickness.png` ready for `species_pbr_flora.gdshader`).
