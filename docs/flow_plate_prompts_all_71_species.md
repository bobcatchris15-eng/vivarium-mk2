# Vivarium Mk 2 — Complete 71-Species Flow Agent Texture Plate Prompt Pack

**Pipeline Target:** `tools/process_wave1_plates.py` -> `src/RenderClient/assets/species/<species_id>/`  
**Strategy:**
- **12 Shared Tileable Stem/Bark/Pseudostem/Caudex Plates** (keeps `StemMeshBuilder` batched and GTX 1080 VRAM lean; `species_pbr_flora.gdshader` layers per-species `stem_color`, `stem_woodiness`, Worley lenticels, cracks, lichen, and basal moss on top).
- **71 Bespoke Per-Species Leaf / Frond / Mat / Hero Organ Plates** (every species in `SPECIES_CATALOG_MK2.md` gets its own unmistakable silhouette, venation, and tactile surface—never generic recolors, never cute/cartoon/neon).

---

## Global Technical Framing Rules (Prepend to Every Flow Batch)

- **CUTOUT PLATES (`[CUTOUT]` — keyed by `key_and_crop_organ`):**
  > Orthogonal straight top-down flat-lay botanical specimen scan on a completely solid, uniform neutral mid-gray (`#808080`) background with zero cast shadows, zero vignette, and zero color cast. Petiole or attachment base centered at the bottom edge, distal tip pointing straight up, ~8% neutral gray margin on all 4 sides. Even diffuse overcast light-table illumination so luminance cleanly encodes surface height for Sobel normal extraction. Photorealistic, tactile, slightly uncanny real-ecology specimen.
- **TILEABLE PLATES (`[TILEABLE]` — processed by `make_seamless_square`):**
  > Seamless 1:1 square orthogonal macro texture plate filling 100% of the frame edge-to-edge, zero perspective distortion, zero depth-of-field blur at edges, completely flat diffuse overcast lighting with no directional shadows. Photorealistic PBR albedo scan.

---

## Verified High-Res Grounding References (Wikimedia Commons)

- **Fern Sori:** [Fern Sori Pattern](https://commons.wikimedia.org/wiki/File:Fern_sori_pattern.jpg) | [Polypodium Fern Sori](https://commons.wikimedia.org/wiki/File:Fern_Sori.JPG)
- **Palm / Cycad Leaf-Sheath Trunk:** [Royal Palm Leaf Sheath](https://commons.wikimedia.org/wiki/File:Royal_Palm_Leaf_Sheath.jpg)
- **Pachycaul Caudex Bark:** [Dioscorea elephantipes Caudex](https://commons.wikimedia.org/wiki/File:Testudinaria_elephantipes_montana3.jpg)
- **Stinkhorn Veil & Spongy Stipe:** [Phallus indusiatus](https://commons.wikimedia.org/wiki/File:Phallus_indusiatus_83435607.jpg) | [Phallus indusiatus Gallery](https://commons.wikimedia.org/wiki/Category:Phallus_indusiatus)
- **Pitcher Peristome & Urn:** [Nepenthes northiana Peristome](https://commons.wikimedia.org/wiki/File:Nepenthes_northiana_pitcher_peristome.jpg) | [Nepenthes Upper Pitcher](https://commons.wikimedia.org/wiki/File:Nepenthes_macrovulgaris_upper_pt.jpg)
- **Succulent Window Leaves:** [Dissected Lithops](https://commons.wikimedia.org/wiki/File:Dissected_Lithops_0133_(3137859955).jpg) | [Succulents Gallery](https://commons.wikimedia.org/wiki/Category:Succulents)
- **Corky Woody Galls:** [Oak Gall Cynips quercusfolii](https://commons.wikimedia.org/wiki/File:Cynips_quercusfolii_02.JPG) | [Oak Galls Gallery](https://commons.wikimedia.org/wiki/Category:Galls_on_Quercus)
- **Shelf Conks & Bark:** [Ganoderma Shelf Conks](https://commons.wikimedia.org/wiki/File:Conks_(8931867138).jpg) | [Bracket Fungi Gallery](https://commons.wikimedia.org/wiki/Category:Bracket_fungi)
- **Leaf Venation & Aroids:** [Leaf Veins Gallery](https://commons.wikimedia.org/wiki/Category:Leaf_veins)
- **Climbing Tendrils:** [Plant Tendrils Gallery](https://commons.wikimedia.org/wiki/Category:Tendrils)

---

## Part 0 — 12 Shared Tileable Stem, Bark, Pseudostem & Caudex Plates `[TILEABLE]`

| ID | Filename | Ground Ref | Flow Prompt (`[TILEABLE]` rules apply) |
|---|---|---|---|
| `S01` | `stem_leaf_sheath_fibrous.png` | [Royal Palm Leaf Sheath](https://commons.wikimedia.org/wiki/File:Royal_Palm_Leaf_Sheath.jpg) | Overlapping fibrous dark olive-brown leaf-base sheaths forming a palm/cycad pseudostem, matted hair-like vascular fibers, weathered stepped collar scars, fine vertical striations, damp lichen flecks. |
| `S02` | `stem_caudex_corky.png` | [Dioscorea Caudex](https://commons.wikimedia.org/wiki/File:Testudinaria_elephantipes_montana3.jpg) | Deeply fissured corky polygonal plates of an ancient water-storing pachycaul caudex, muted ash-umber and dusty ochre ridges, dark crevices, dry gritty matte cork micro-texture. |
| `S03` | `stem_woody_lenticel.png` | [Ganoderma & Beech Bark](https://commons.wikimedia.org/wiki/File:Conks_(8931867138).jpg) | Weathered woodland shrub bark with horizontal corky lenticel bumps, shallow longitudinal fissures, charcoal-taupe and warm walnut tones, sparse damp olive algae and crustose lichen flecks. |
| `S04` | `stem_silica_cane.png` | [Leaf Veins Gallery](https://commons.wikimedia.org/wiki/Category:Leaf_veins) | Vertical ribbed silica-rich reed/horsetail culm skin, fine parallel longitudinal grooves, muted sage-olive and bruised bronze internodes, faint pale powdery wax bloom, tiny stomatal pores. |
| `S05` | `stem_spongy_stipe.png` | [Phallus indusiatus](https://commons.wikimedia.org/wiki/File:Phallus_indusiatus_83435607.jpg) | Porous spongy cellular fungal stipe skin, tiny irregular sunken foam-like pits, damp translucent bone-ivory ridges, faint warm grey-ochre bruising, subtle moist sheen. |
| `S06` | `stem_succulent_window.png` | [Dissected Lithops](https://commons.wikimedia.org/wiki/File:Dissected_Lithops_0133_(3137859955).jpg) | Thick fleshy succulent epidermis, mottled slate-olive and muted russet-plum coloration, cloudy semi-translucent window patches, tiny sunken stomata dots, chalky pruinose wax bloom. |
| `S07` | `stem_vine_cord.png` | [Plant Tendrils Gallery](https://commons.wikimedia.org/wiki/Category:Tendrils) | Tough twisted reddish-brown woody vine bark, spiraling fibrous ridges, tiny calloused aerial rootlet nubs, faint dark resin streaks, matte weathered surface. |
| `S08` | `stem_herbaceous_velvet.png` | [Leaf Veins Gallery](https://commons.wikimedia.org/wiki/Category:Leaf_veins) | Fleshy dark olive-green herbaceous petiole and stem skin covered in fine matte silvery-rust trichome hairs, subtle lengthwise vascular ribbing, slight purple-brown nodal staining. |
| `S09` | `stem_bog_peat_bark.png` | [Ganoderma & Beech Bark](https://commons.wikimedia.org/wiki/File:Conks_(8931867138).jpg) | Peeling papery rust-mahogany wetland shrub bark, thin curling flaky layers over damp dark cinnamon inner bark, scattered pale grey bog-lichen crusts. |
| `S10` | `stem_bramble_prickle.png` | [Plant Tendrils Gallery](https://commons.wikimedia.org/wiki/Category:Tendrils) | Glaucous purplish-slate woody bramble cane with pale waxy bloom, sparse stout dark-tipped thorn bases, fine longitudinal stretch striations. |
| `S11` | `stem_aquatic_rhizome.png` | [Leaf Veins Gallery](https://commons.wikimedia.org/wiki/Category:Leaf_veins) | Wet dark silt-stained submerged aquatic stem and rhizome skin, smooth olive-charcoal epidermis with tiny pale aerenchyma air-pore speckles and faint diatom biofilm sheen. |
| `S12` | `stem_bone_husk.png` | [Oak Gall](https://commons.wikimedia.org/wiki/File:Cynips_quercusfolii_02.JPG) | Pale bleached ash-ivory angular woody shrub bark, dry parchment-like longitudinal cracks, dark charcoal nodal joints, brittle arid-adapted scrub texture. |

---

## Part 1 — Stratum 2: Understory & Shrubs (15 Species) `[CUTOUT]`

1. **`knuckle_cane_reed`** *(Stem: `S04`)* — **Leaf (`knuckle_cane_reed_leaf.png`):** Single long narrow arching silica-edged reed blade pointing straight up, muted olive-slate with pale central midrib, faint dark purple nodal sheath wrap at base, fine parallel striations.
2. **`bladder_gourd_shrub`** *(Stem: `S03`)* — **Leaf (`bladder_gourd_shrub_leaf.png`):** Single deeply 3-lobed leathery woodland shrub leaf, matte forest-olive with raised pale-tan reticulate veins and tiny amber resin glands along margins. **Hero Organ (`bladder_gourd_shrub_organ.png`):** Single lumpy asymmetrical corky tan-ochre bladder gall seated in a pinched scaly brown calyx ([Oak Gall Ref](https://commons.wikimedia.org/wiki/File:Cynips_quercusfolii_02.JPG)).
3. **`soot_velvet_giant_forb`** *(Stem: `S08`)* — **Leaf (`soot_velvet_giant_forb_leaf.png`):** Massive broad peltate/cordate leaf in deep charcoal-emerald and sooty plum-green, plush velvety matte surface, thick pale-bronze radiating structural ribs, subtly scalloped margin ([Leaf Veins Ref](https://commons.wikimedia.org/wiki/Category:Leaf_veins)).
4. **`tallow_bell_stalk`** *(Stem: `S08`)* — **Leaf (`tallow_bell_stalk_leaf.png`):** Lanceolate matte blue-green stem leaf with waxy dusty coating and faint dark midrib. **Hero Organ (`tallow_bell_stalk_organ.png`):** Single pendulous waxy tallow-cream tubular bell husk with bruised olive-mauve longitudinal ribs and papery split calyx.
5. **`thigmotropic_resin_strangler`** *(Stem: `S07`)* — **Leaf (`thigmotropic_resin_strangler_leaf.png`):** Asymmetric leathery dark olive-bronze climbing leaf with sunken pale veins and a wiry dark-brown corkscrewing tendril ending in a tiny calloused adhesive disc ([Tendrils Ref](https://commons.wikimedia.org/wiki/Category:Tendrils)). **Hero Organ (`thigmotropic_resin_strangler_organ.png`):** Cluster of translucent dark honey-amber resin tear droplets oozing from a corky bark node.
6. **`bell_rung_cane_horsetail`** *(Stem: `S04`)* — **Organ (`bell_rung_cane_horsetail_organ.png`):** Single whorled nodal collar of dark tooth-like black-tipped sheath scales with fine jointed green-grey needle-like side branchlets radiating symmetrically upward.
7. **`sponge_gall_elderbrush`** *(Stem: `S03`)* — **Leaf (`sponge_gall_elderbrush_leaf.png`):** Odd-pinnate compound leaf with 5 serrated dark mossy-green leaflets, wrinkled bullate surface, slight russet edge nibbles. **Hero Organ (`sponge_gall_elderbrush_organ.png`):** Lumpy, porous, sponge-textured ochre-brown woody stem gall speckled with dark warty pores ([Oak Gall Ref](https://commons.wikimedia.org/wiki/File:Cynips_quercusfolii_02.JPG)).
8. **`lattice_veil_stinkhorn`** *(Stem: `S05`)* — **Hero Organ (`lattice_veil_stinkhorn_organ.png`):** Pitted honeycomb conical stinkhorn cap coated in dark olive-umber gleba above an irregular polygonal lattice indusium net skirt in muted fleshy salmon-ochre and dusty terracotta ([Phallus indusiatus Ref](https://commons.wikimedia.org/wiki/File:Phallus_indusiatus_83435607.jpg)).
9. **`tiered_pagoda_dogwood`** *(Stem: `S03`)* — **Leaf (`tiered_pagoda_dogwood_leaf.png`):** Elliptic shade-adapted leaf with distinctive deeply arcuate parallel veins curving smoothly toward a sharp drip-tip, muted cool forest-green with faint burgundy-bronze margin blush ([Leaf Veins Ref](https://commons.wikimedia.org/wiki/Category:Leaf_veins)).
10. **`wax_lantern_kalmia`** *(Stem: `S09`)* — **Leaf (`wax_lantern_kalmia_leaf.png`):** Thick stiff evergreen leathery oval leaf, deep glossy slate-green upper lamina with slightly rolled-under margins. **Hero Organ (`wax_lantern_kalmia_organ.png`):** Cluster of 3 angular, pentagonal waxy dusty-rose and parchment-cream lantern seed capsules with dark brown style spikes.
11. **`brook_tassel_willowwort`** *(Stem: `S09`)* — **Leaf (`brook_tassel_willowwort_leaf.png`):** Narrow elongated riparian willow-like leaf, muted sage-green with fine silvery undersides and slight reddish midrib. **Hero Organ (`brook_tassel_willowwort_organ.png`):** Slender nodding fuzzy dusty-ochre catkin tassel with fine silky spore filaments.
12. **`fenestrate_rib_aralia`** *(Stem: `S03`)* — **Leaf (`fenestrate_rib_aralia_leaf.png`):** Dramatic palmate 7-lobed cloud-forest leaf with deep narrow sinuses and irregular natural fenestration holes between thick raised pale-green ribs, waxy dark jungle-emerald cuticle.
13. **`peat_wing_myrtle`** *(Stem: `S09`)* — **Leaf (`peat_wing_myrtle_leaf.png`):** Small aromatic wedge-shaped bog-myrtle leaf, toothed only near the blunt tip, muted olive-grey dotted with tiny glistening golden-amber resin glands (nitrogen-fixing shrub).
14. **`gnarl_loom_drupebrush`** *(Stem: `S03`)* — **Leaf (`gnarl_loom_drupebrush_leaf.png`):** Twisted, slightly folded leathery olive-charcoal leaf with prominent dark purple-plum sunken reticulate veins and gnarled margins. **Hero Organ (`gnarl_loom_drupebrush_organ.png`):** Tight cluster of glossy dark plum-black wrinkled drupelets seated in a fibrous bract cup.
15. **`jaw_spindle_candelabra`** *(Stem: `S12`)* — **Leaf (`jaw_spindle_candelabra_leaf.png`):** Narrow, stiff, slightly serrated grey-olive scrub leaf. **Hero Organ (`jaw_spindle_candelabra_organ.png`):** Angular four-lobed pale bone-ivory woody husk capsule splitting open like jaws to reveal muted rust-red aril seeds inside.

---

## Part 2 — Stratum 3: Microcanopy & Mid-Story (21 Species) `[CUTOUT]`

16. **`silt_umbrella_fern`** *(Stem: `S01`)* — **Leaf (`silt_umbrella_fern_leaf.png`):** Single bipinnate woodland fern frond pointing straight up, mossy-green pinnae studded with neat rows of raised rust-brown spore sori bumps along veins ([Fern Sori Ref](https://commons.wikimedia.org/wiki/File:Fern_sori_pattern.jpg)).
17. **`hump_leaf_bramble`** *(Stem: `S10`)* — **Leaf (`hump_leaf_bramble_leaf.png`):** Trifoliate deeply bullate/puckered bramble leaf with humped blistered texture between veins, toothed edges, dark bronze-green with tiny curved prickles along the central petiole.
18. **`pitcher_cowl_fungus`** *(Stem: `S05`)* — **Hero Organ (`pitcher_cowl_fungus_organ.png`):** Upright ribbed tubular pitcher urn in mottled olive-umber and bruised maroon, finely ridged waxy peristome lip collar, overhanging veined operculum cowl hood ([Nepenthes Ref](https://commons.wikimedia.org/wiki/File:Nepenthes_northiana_pitcher_peristome.jpg)).
19. **`pelt_shield_forb`** *(Stem: `S08`)* — **Leaf (`pelt_shield_forb_leaf.png`):** Round peltate shield-shaped shade leaf with off-center radiating pale-jade veins, matte dark-olive velvet lamina, slightly cupped rain-catching center and wavy margin ([Leaf Veins Ref](https://commons.wikimedia.org/wiki/Category:Leaf_veins)).
20. **`rattle_sedge_tussock`** *(Stem: `S04`)* — **Leaf (`rattle_sedge_tussock_leaf.png`):** Single stiff V-folded arching sedge blade, muted grey-green with dry papery tan tip. **Hero Organ (`rattle_sedge_tussock_organ.png`):** Slender nodding brown papery inflated rattle-bract seed spikelet.
21. **`bellows_frond_cycad`** *(Stem: `S01`)* — **Leaf (`bellows_frond_cycad_leaf.png`):** Single stiff, leathery pinnate cycad frond with glossy dark emerald-slate rigid leaflets angled slightly forward like pleated louvers ([Royal Palm Sheath Ref](https://commons.wikimedia.org/wiki/File:Royal_Palm_Leaf_Sheath.jpg)). **Hero Organ (`bellows_frond_cycad_organ.png`):** Compact scaly woody rust-ochre cycad cone with hexagonal armored sporophyll plates.
22. **`wax_bead_umbrella_sedge`** *(Stem: `S04`)* — **Leaf (`wax_bead_umbrella_sedge_leaf.png`):** Radial umbrella whorl of 7 narrow grass-like olive bracts fanning cleanly from a central stem top, tipped with tiny matte ivory-wax bead spikelets.
23. **`chalk_plate_shelf_cluster`** *(Stem: `S03`)* — **Hero Organ (`chalk_plate_shelf_cluster_organ.png`):** Top-down fan-shaped woody bracket polypore conk, flat bark-attachment edge at bottom, weathered concentric rings in dusty chalk-grey, muted umber, and charcoal crust with pale ochre rim ([Ganoderma Ref](https://commons.wikimedia.org/wiki/File:Conks_(8931867138).jpg)).
24. **`copper_scale_tea_bush`** *(Stem: `S03`)* — **Leaf (`copper_scale_tea_bush_leaf.png`):** Glossy serrated oval tea-bush leaf, deep olive-emerald maturing with fine metallic copper-russet scale-like trichome speckles along the midrib and margins.
25. **`resin_needle_krummholz`** *(Stem: `S03`)* — **Leaf (`resin_needle_krummholz_leaf.png`):** Dense gnarled conifer spray of short, stiff, dusty blue-green needles clustered tightly around a dark twig with tiny hardened white-amber pitch resin beads.
26. **`cinder_plume_bottlebrush`** *(Stem: `S12`)* — **Leaf (`cinder_plume_bottlebrush_leaf.png`):** Narrow rigid dry-adapted grey-sage lance leaf. **Hero Organ (`cinder_plume_bottlebrush_organ.png`):** Cylindrical brush-like plume of fine dusty burnt-terracotta and charcoal-ash stamen filaments around a woody rachis.
27. **`shuttlecock_plume_fern`** *(Stem: `S01`)* — **Leaf (`shuttlecock_plume_fern_leaf.png`):** Tall, symmetrically tapered ostrich-fern-style pinnate frond, crisp matte lime-olive pinnae narrowing smoothly toward both base and tip, clean dark midrib ([Fern Sori Ref](https://commons.wikimedia.org/wiki/File:Fern_Sori.JPG)).
28. **`ribbed_drum_hosta`** *(Stem: `S08`)* — **Leaf (`ribbed_drum_hosta_leaf.png`):** Broad, heavily corrugated ovate shade leaf with deep parallel pleated troughs, waxy glaucous blue-jade and muted forest-green stripes, elongated rain-shedding drip-tip ([Leaf Veins Ref](https://commons.wikimedia.org/wiki/Category:Leaf_veins)).
29. **`mottled_parasol_mandrake`** *(Stem: `S08`)* — **Leaf (`mottled_parasol_mandrake_leaf.png`):** Circular deeply cleft 6-lobed umbrella-like leaf, muted woodland green heavily mottled with irregular bruised bronze-brown and pale sage camo blotches.
30. **`mist_feather_spire_forb`** *(Stem: `S08`)* — **Leaf (`mist_feather_spire_forb_leaf.png`):** Finely divided lacy tripinnate fern-like herbaceous leaf in soft dusty sage. **Hero Organ (`mist_feather_spire_forb_organ.png`):** Narrow erect feathery panicle spire of tiny matte bone-cream and pale dusty-mauve florets.
31. **`slate_sabre_flag`** *(Stem: `S04`)* — **Leaf (`slate_sabre_flag_leaf.png`):** Tall, flat, sword-shaped iris-like waterside blade, smooth matte blue-slate and muted teal-olive with sharp lengthwise keel and dark wet base.
32. **`whorl_plume_mare_tail`** *(Stem: `S04`)* — **Leaf (`whorl_plume_mare_tail_leaf.png`):** Delicate billowy whorl of 12–16 hair-fine soft olive-green linear leaflets radiating from a central stem node like an underwater/emergent bottle-brush.
33. **`flint_dagger_rosette`** *(Stem: `S02`)* — **Leaf (`flint_dagger_rosette_leaf.png`):** Rigid, thick, triangular-sectioned agave-like dagger leaf, matte flint-grey and dusty olive with serrated dark charcoal teeth along edges and a sharp dark terminal spine ([Succulents Ref](https://commons.wikimedia.org/wiki/Category:Succulents)).
34. **`amber_antler_clavaria`** *(Stem: `S05`)* — **Hero Organ (`amber_antler_clavaria_organ.png`):** Dichotomously branching coral-fungus antler cluster in waxy muted honey-amber and ochre-tan, slightly wrinkled vertical grooves, blunt dusty-brown tips.
35. **`hook_comb_velvet_fern`** *(Stem: `S01`)* — **Leaf (`hook_comb_velvet_fern_leaf.png`):** Narrow comb-like pinnate fern frond with velvety dark emerald-charcoal pinnae, each leaflet tip curving into a subtle asymmetrical hook, bronze-brown rachis ([Fern Sori Ref](https://commons.wikimedia.org/wiki/File:Fern_Sori.JPG)).
36. **`goblet_snare_rush`** *(Stem: `S04`)* — **Hero Organ (`goblet_snare_rush_organ.png`):** Slender twisted tubular bog-rush stalk flaring at top into a tiny helical bristle-rimmed goblet snare cup in muted olive-bronze and rusty red ([Nepenthes Ref](https://commons.wikimedia.org/wiki/File:Nepenthes_macrovulgaris_upper_pt.jpg)).

---

## Part 3 — Stratum 4: Groundcover & Micro-Understory (21 Species) `[CUTOUT]` *(unless marked `[TILEABLE]`)*

37. **`cleft_ear_herb`** *(Stem: `S08`)* — **Leaf (`cleft_ear_herb_leaf.png`):** Deeply bilobed kidney/ear-shaped low woodland leaf with a dramatic central cleft, matte moss-green with pale velvety hairs and purplish-brown underside edge.
38. **`wire_stitch_runner`** *(Stem: `S07`)* — **Leaf (`wire_stitch_runner_leaf.png`):** Tiny paired round dark-olive creeper leaves on a hair-thin dark bronze-wire runner segment with tiny adventitious rootlet nubs ([Tendrils Ref](https://commons.wikimedia.org/wiki/Category:Tendrils)).
39. **`bristle_mat_turf`** *(Stem: `S04`)* — **Leaf (`bristle_mat_turf_leaf.png`):** Tight radiating tuft of fine stiff bristle-like olive-khaki grass blades with subtle dry tan tips.
40. **`litter_tongue_sedge`** *(Stem: `S04`)* — **Leaf (`litter_tongue_sedge_leaf.png`):** Short, broad, strap-like arching forest sedge blade in muted olive-brown and dark sage with wrinkled transverse creases.
41. **`silt_cress_creeper`** *(Stem: `S08`)* — **Leaf (`silt_cress_creeper_leaf.png`):** Small pinnately lobed riparian cress leaf, crisp succulent bright-olive lamina with slightly scalloped wet margins and dark silt-speckled petiole.
42. **`dew_lens_puddle_violet`** *(Stem: `S08`)* — **Leaf (`dew_lens_puddle_violet_leaf.png`):** Small glossy dark emerald heart-shaped leaf with deeply sunken veins and tiny clear dew-lens bead blisters along the scalloped margin.
43. **`pebble_toe_succulent`** *(Stem: `S06`)* — **Leaf (`pebble_toe_succulent_leaf.png`):** Plump, faceted, pebble-shaped succulent wedge leaf, mottled slate-olive and dusty taupe with a cloudy semi-translucent flat apical window ([Dissected Lithops Ref](https://commons.wikimedia.org/wiki/File:Dissected_Lithops_0133_(3137859955).jpg)).
44. **`spore_quill_lawn_rush`** *(Stem: `S04`)* — **Leaf (`spore_quill_lawn_rush_leaf.png`):** Cluster of 5 slender upright hollow quill-like rush blades in dark olive-green with tiny dark brown basal spore-sac swellings.
45. **`jade_shamrock_sorrel_mat`** *(Stem: `S08`)* — **Leaf (`jade_shamrock_sorrel_mat_leaf.png`):** Compact trifoliate nitrogen-fixing groundcover leaf (three heart-notched obcordate leaflets radiating from center), velvety matte jade-olive with faint dusty burgundy chevron near base.
46. **`creeping_garnet_cotoneaster`** *(Stem: `S07`)* — **Leaf (`creeping_garnet_cotoneaster_leaf.png`):** Herringbone spray of tiny thick glossy dark-olive oval leaves paired with 2–3 muted dark garnet-russet matte pome berries.
47. **`peacock_scale_spikemoss`** *(Stem: `S08`)* — **Leaf (`peacock_scale_spikemoss_leaf.png`):** Flat branching fan of overlapping scale-like *Selaginella* microphylls in deep shaded forest-teal and muted iridescent slate-emerald (natural damp sheen, never neon).
48. **`copper_rim_pennywort_mat`** *(Stem: `S08`)* — **Leaf (`copper_rim_pennywort_mat_leaf.png`):** Round scalloped umbrella-like pennywort leaf with central petiole dimple, waxy damp meadow-green bordered by a thin oxidized copper-russet rim.
49. **`frost_vein_deadnettle_patch`** *(Stem: `S08`)* — **Leaf (`frost_vein_deadnettle_patch_leaf.png`):** Pointed toothed heart-shaped nettle leaf, dark forest-green with dramatic silvery-frost white blotched midrib band and wrinkled matte hair texture.
50. **`black_wire_maidenhair_patch`** *(Stem: `S07`)* — **Leaf (`black_wire_maidenhair_patch_leaf.png`):** Delicate fan-shaped maidenhair fern frond with glossy jet-black wire-thin branching rachis and tiny lobed pale-jade wedge pinnules.
51. **`sunstone_thyme_cushion`** *(Stem: `S03`)* — **Leaf (`sunstone_thyme_cushion_leaf.png`):** Tight woody micro-sprig of tiny oval greyish-olive aromatic thyme leaves dotted with subtle golden-ochre oil glands and dusty pale-tan calyx bracts.
52. **`velvet_lobelia_trail_mat`** *(Stem: `S08`)* — **Leaf (`velvet_lobelia_trail_mat_leaf.png`):** Trailing spray of small toothed dark bronze-olive oval leaves with tiny muted indigo-slate asymmetrical two-lipped micro-florets.
53. **`silver_awn_meadow_sward`** *(Stem: `S04`)* — **Leaf (`silver_awn_meadow_sward_leaf.png`):** Fine arching tuft of narrow glaucous silver-sage fescue blades with delicate papery silvery-tan bristle awns at the tips.
54. **`ruby_bead_stonecrop_mat`** *(Stem: `S06`)* — **Leaf (`ruby_bead_stonecrop_mat_leaf.png`):** Tight creeping sprig of plump bead-like succulent stonecrop leaves transitioning from dusty jade at the base to muted sun-stressed ruby-bronze at the tips ([Succulents Ref](https://commons.wikimedia.org/wiki/Category:Succulents)).
55. **`fen_pearl_cranberry_weave`** *(Stem: `S09`)* — **Leaf (`fen_pearl_cranberry_weave_leaf.png`):** Wiry bog-creeper sprig with tiny leathery rolled-edge dark-olive leaves and 2 pale speckled dusty-rose/ivory bog-pearl berries.
56. **`emerald_velvet_bolster_moss`** *(Stem: `S08`)* — **`[TILEABLE]` (`emerald_velvet_bolster_moss_tile.png`):** Dense plush cushion-moss surface packed with thousands of tiny star-like damp emerald and olive-gold gametophyte shoots, deep micro-shadowed crevices.
57. **`velvet_spur_knucklewort`** *(Stem: `S08`)* — **Leaf (`velvet_spur_knucklewort_leaf.png`):** Thick hand-lobed 5-fingered low herb leaf in deep matte plum-velvet and dark forest-olive with prominent pale knotted vein knuckles.

---

## Part 4 — Stratum 5: Mosses, Lichens & Epiphytes (7 Species)

58. **`calcifying_drip_moss`** *(Stem: `S08`)* — **`[TILEABLE]` (`calcifying_drip_moss_tile.png`):** Feathery trailing wet bryophyte weft crusted at the lower tips with chalky white-ochre mineral tufa calcium deposits, deep damp olive-green upper fronds.
59. **`turgor_bladder_lichen`** *(Stem: `S02`)* — **`[TILEABLE]` (`turgor_bladder_lichen_tile.png`):** Foliose ruffled grey-sage lichen lobes covered in swollen pale chartreuse-grey blister-like turgor pockets and dark brown saucer apothecia.
60. **`beard_skein_epiphyte`** *(Stem: `S07`)* — **`[CUTOUT]` (`beard_skein_epiphyte_leaf.png`):** Hanging tangled skein of pale dusty sage-grey filamentous *Usnea*/air-plant strands coated in fine fuzzy water-absorbing trichome scales (attachment knot at top/bottom center).
61. **`tank_cradle_rosette`** *(Stem: `S02`)* — **`[CUTOUT]` (`tank_cradle_rosette_leaf.png`):** Single stiff, deeply channeled bromeliad strap leaf with wide purple-brown water-holding basal sheath, waxy olive-green barred blade, and finely toothed margins.
62. **`glass_bead_mist_lichen`** *(Stem: `S02`)* — **`[TILEABLE]` (`glass_bead_mist_lichen_tile.png`):** Crustose pale seafoam-ash lichen thallus studded with tiny glossy translucent mist-catching soredia beads and dark charcoal prothallus borders.
63. **`rust_comb_bark_moss`** *(Stem: `S08`)* — **`[TILEABLE]` (`rust_comb_bark_moss_tile.png`):** Overlapping comb-like pleurocarpous bark moss fronds transitioning from damp dark olive to oxidized rust-amber tips, fine feathery branching.
64. **`siphon_bulb_air_vine`** *(Stem: `S07`)* — **`[CUTOUT]` (`siphon_bulb_air_vine_leaf.png`):** Slender epiphyte vine segment with thick waxy dark-olive oval leaf paired with a swollen translucent olive-amber water-storing siphon pseudobulb and pale velamen aerial rootlets.

---

## Part 5 — Stratum 6: Fully Aquatic Flora (7 Species) `[CUTOUT]`

65. **`ribbon_vein_current_weed`** *(Stem: `S11`)* — **Leaf (`ribbon_vein_current_weed_leaf.png`):** Single long undulating translucent submerged *Vallisneria*-like ribbon blade, undulating ruffled margins, deep olive-bronze with prominent pale parallel longitudinal air-channel veins.
66. **`pebble_clasp_river_pod`** *(Stem: `S11`)* — **Leaf (`pebble_clasp_river_pod_leaf.png`):** Flat, ruffled, kelp-like riffle-adapted thallus frond in dark wet olive-charcoal with tiny fleshy basal holdfast lobes and faint silt speckling.
67. **`bubble_comb_creek_moss`** *(Stem: `S11`)* — **Leaf (`bubble_comb_creek_moss_leaf.png`):** Feathery dark emerald-black submerged creek-moss spray covered in tiny glistening silver oxygen pearling micro-bubbles trapped along fine pinnate leaflets.
68. **`lantern_bladder_wort`** *(Stem: `S11`)* — **Leaf (`lantern_bladder_wort_leaf.png`):** Finely divided hair-like submerged aquatic filament spray studded with tiny translucent olive-amber pear-shaped suction trap bladders.
69. **`coin_pelt_floating_mat`** *(Stem: `S11`)* — **Leaf (`coin_pelt_floating_mat_leaf.png`):** Single flat circular floating water-pad leaf with hydrophobic waxy matte olive-emerald upper surface, faint concentric water-ring texture, and slightly notched dark reddish rim.
70. **`chimney_spore_bog_lotus`** *(Stem: `S11`)* — **Leaf (`chimney_spore_bog_lotus_leaf.png`):** Circular slightly cupped waxy blue-green emergent lotus pad with radiating pale veins. **Hero Organ (`chimney_spore_bog_lotus_organ.png`):** Flat-topped conical porous bog-lotus seed pod in weathered dark olive-umber with sunken chimney-like spore pits.
71. **`silt_curtain_horn_alga`** *(Stem: `S11`)* — **Leaf (`silt_curtain_horn_alga_leaf.png`):** Dense whorled spray of forked, bristly dark olive-charcoal hornwort needles dusted with fine brownish pond silt particles.
