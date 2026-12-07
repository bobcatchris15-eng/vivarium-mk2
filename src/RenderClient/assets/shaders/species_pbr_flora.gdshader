shader_type spatial;
render_mode cull_disabled, depth_draw_opaque, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_alpha_tex : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D orm_thickness_tex : filter_linear_mipmap_anisotropic, repeat_disable;

uniform bool has_secondary_tex = false;
uniform sampler2D secondary_albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D secondary_normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D secondary_orm_tex : filter_linear_mipmap_anisotropic, repeat_disable;

uniform bool has_stem_pbr = false;
uniform sampler2D stem_albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D stem_normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D stem_roughness_tex : filter_linear_mipmap_anisotropic, repeat_enable;

uniform bool has_organ_pbr = false;
uniform sampler2D organ_normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D organ_roughness_tex : filter_linear_mipmap_anisotropic, repeat_enable;

uniform vec3 stem_color : source_color = vec3(0.32, 0.26, 0.18);
uniform float stem_woodiness : hint_range(0.0, 1.0) = 1.0;
uniform vec3 secondary_color : source_color = vec3(0.55, 0.32, 0.14);
uniform float secondary_clearcoat : hint_range(0.0, 1.0) = 0.38;
uniform vec3 tertiary_color : source_color = vec3(0.65, 0.60, 0.62);
uniform float tertiary_roughness : hint_range(0.05, 1.0) = 0.92;
uniform float tertiary_fuzz : hint_range(0.0, 1.0) = 0.75;
uniform vec3 leaf_albedo_tint : source_color = vec3(1.0, 1.0, 1.0);
uniform float leaf_velvet : hint_range(0.0, 1.0) = 0.0;
uniform float secondary_roughness : hint_range(0.05, 1.0) = 0.35;
uniform vec3 backlight_tint : source_color = vec3(0.45, 0.65, 0.18);
uniform float backlight_strength : hint_range(0.0, 1.5) = 0.55;
uniform float cuticle_clearcoat : hint_range(0.0, 1.0) = 0.22;
uniform float specular_strength : hint_range(0.0, 0.6) = 0.14;
uniform float roughness_scale : hint_range(0.2, 1.6) = 1.0;
uniform bool is_aquatic = false;
uniform bool is_slime = false;
uniform bool is_tileable = false;
uniform bool use_alpha_scissor = true;
// 0 = legacy stage meshes (grow along +Y, no unfurl), 1 = organ-kit parts (leaf blades grow along
// local -Z in mesh space; UV2.y tip_t drives furl/unfurl from signed instance maturity).
uniform int unfurl_mode = 0;
uniform bool is_merged_stems = false;
uniform bool disable_part_jitter = false;

uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.28;
uniform float hex_apothem = 3.4641016;
uniform float wind_strength : hint_range(0.0, 0.08) = 0.0;

uniform sampler2D terrain_height_tex : filter_linear, repeat_disable;
uniform bool enable_terrain_conform = false;
uniform int ground_conform_mode = 1; // 0=ConformingMat, 1=ArchingSupported, 2=FloatingOrHanging
uniform float basal_conform_height = 0.24;
uniform float root_anchor_radius = 0.09;
uniform float ground_clearance = 0.012;
uniform float support_cushion = 0.055;

varying vec3 v_world_pos;
varying vec3 v_local_pos;
varying vec2 v_uv;
varying vec2 v_uv2;
varying vec4 v_custom; // (signed maturity, turgor, senescence, deterministic instance seed)
varying vec4 v_color;  // Linear COLOR_0: r=JointAO, g=AnatomicalTag, b=WartPropensity, a=SubOrganID
varying vec4 v_traits; // Uncorrelated per-instance traits: (u_wart, u_scar, u_speckle, u_warp)

// --- Fast deterministic 3D hashes, value noise & Worley cellular noise ---
float hash31(vec3 p) {
    p = fract(p * vec3(443.8975, 397.2973, 491.1871));
    p += dot(p, p.yzx + 19.19);
    return fract((p.x + p.y) * p.z);
}

vec3 hash33(vec3 p) {
    p = fract(p * vec3(443.8975, 397.2973, 491.1871));
    p += dot(p, p.yxz + 19.19);
    return fract((p.xxy + p.yxx) * p.zyx);
}

float vnoise3(vec3 p) {
    vec3 i = floor(p);
    vec3 f = fract(p);
    vec3 u = f * f * (3.0 - 2.0 * f);
    float n000 = hash31(i + vec3(0.0, 0.0, 0.0));
    float n100 = hash31(i + vec3(1.0, 0.0, 0.0));
    float n010 = hash31(i + vec3(0.0, 1.0, 0.0));
    float n110 = hash31(i + vec3(1.0, 1.0, 0.0));
    float n001 = hash31(i + vec3(0.0, 0.0, 1.0));
    float n101 = hash31(i + vec3(1.0, 0.0, 1.0));
    float n011 = hash31(i + vec3(0.0, 1.0, 1.0));
    float n111 = hash31(i + vec3(1.0, 1.0, 1.0));
    float nx00 = mix(n000, n100, u.x);
    float nx10 = mix(n010, n110, u.x);
    float nx01 = mix(n001, n101, u.x);
    float nx11 = mix(n011, n111, u.x);
    float nxy0 = mix(nx00, nx10, u.y);
    float nxy1 = mix(nx01, nx11, u.y);
    return mix(nxy0, nxy1, u.z);
}

// Fast 8-tap 2x2x2 3D Worley cellular noise returning (min_dist_f1, cell_random_id) — 3.4x faster than 3x3x3!
vec2 worley3(vec3 p) {
    vec3 i = floor(p - 0.5);
    vec3 f = p - i;
    float min_d = 8.0;
    float cell_r = 0.0;
    for (int z = 0; z <= 1; z++) {
        for (int y = 0; y <= 1; y++) {
            for (int x = 0; x <= 1; x++) {
                vec3 g = vec3(float(x), float(y), float(z));
                vec3 o = hash33(i + g);
                vec3 diff = g + o - f;
                float d = dot(diff, diff);
                if (d < min_d) {
                    min_d = d;
                    cell_r = o.x;
                }
            }
        }
    }
    return vec2(sqrt(min_d), cell_r);
}

vec3 bump_from_height(vec3 n, vec3 view_pos, float height) {
    vec3 dx = dFdx(view_pos);
    vec3 dy = dFdy(view_pos);
    vec3 rx = cross(dy, n);
    vec3 ry = cross(n, dx);
    float det = dot(dx, rx);
    vec3 grad = (rx * dFdx(height) + ry * dFdy(height)) * sign(det) / max(abs(det), 1e-7);
    return normalize(n - grad);
}

float sample_terrain_y(vec2 xz) {
    vec2 uv = clamp(xz / 8.0 + 0.5, vec2(0.0078125), vec2(0.9921875));
    return texture(terrain_height_tex, uv).r;
}

void vertex() {
    v_uv = UV;
    // Blender's glTF exporter flips V. Growth is authored from root (0) to crown (1).
    v_uv2 = vec2(UV2.x, 1.0 - UV2.y);
    v_custom = INSTANCE_CUSTOM;
    v_color = COLOR;

    // Keep tissue markings attached to the individual as it moves.
    vec3 inst_origin = MODEL_MATRIX[3].xyz;
    vec3 seed_v = vec3(v_custom.w * 37.17, v_custom.w * 19.73, v_custom.w * 53.31);
    float u_wart = hash31(seed_v + vec3(1.1, 3.7, 7.3));
    float u_scar = hash31(seed_v + vec3(5.9, 2.3, 11.1));
    float u_speckle = hash31(seed_v + vec3(13.7, 8.3, 4.1));
    float u_warp = hash31(seed_v + vec3(2.9, 17.3, 6.7));
    v_traits = vec4(u_wart, u_scar, u_speckle, u_warp);

    float turgor = clamp(v_custom.y, 0.0, 1.0);
    float tip_t = clamp(v_uv2.y, 0.0, 1.0);
    float tip2 = tip_t * tip_t;
    float part_tag = v_uv2.x;

    // Sample materials in undeformed mesh space so markings cannot slide with turgor.
    v_local_pos = VERTEX;
    vec3 local_v = VERTEX;
    vec3 local_n = normalize(NORMAL);

    // 1. 3D Worley Wart / Knot / Burl Vertex Displacement on stems & non-leaf organs
    bool is_non_leaf = (part_tag > 0.5);
    bool is_translucent_drop = (part_tag > 1.5 && part_tag <= 2.5 && secondary_roughness < 0.18 && !has_secondary_tex);
    if (is_non_leaf && !is_translucent_drop && !is_slime) {
        float wart_prop = clamp(COLOR.b, 0.0, 1.0);
        // Stronger on instances with higher u_wart, modulated by anatomical mask & sub-organ ID
        float wart_amt = wart_prop * (0.25 + 0.95 * u_wart) * (0.65 + 0.70 * COLOR.a);
        if (wart_amt > 0.08) {
            vec3 wp = local_v * 34.0 + vec3(u_wart * 11.3, u_scar * 7.9, u_warp * 13.7);
            vec2 w = worley3(wp);
            float dome = (1.0 - smoothstep(0.04, 0.42, w.x)) * step(0.46, w.y);
            float attachment = smoothstep(0.45, 0.86, COLOR.r);
            float disp = dome * wart_amt * attachment * (part_tag > 1.5 ? 0.0028 : 0.0014);
            local_v += local_n * disp;
        }
    }

    // 2. Per-instance organic silhouette variation (asymmetric lean +-6 deg, spiral twist +-14 deg, proportion jitter +-10%)
    // Suppressed in isolated lookdev stage (hex_apothem > 100.0), on merged world-space stems, and on socketed bespoke parts
    if (hex_apothem < 100.0 && !is_slime && !is_merged_stems && !disable_part_jitter) {
        vec3 jitter_s = vec3(
            1.0 + (u_warp - 0.5) * 0.20,
            1.0 + (u_scar - 0.5) * 0.18,
            1.0 + (u_speckle - 0.5) * 0.20
        );
        local_v *= jitter_s;
        local_n = normalize(local_n / jitter_s);

        float twist_ang = (u_warp - 0.5) * 0.48 * tip_t; // up to +-14 deg
        float ct = cos(twist_ang);
        float st = sin(twist_ang);
        local_v.xz = vec2(local_v.x * ct - local_v.z * st, local_v.x * st + local_v.z * ct);
        local_n.xz = vec2(local_n.x * ct - local_n.z * st, local_n.x * st + local_n.z * ct);

        float lean_ang = (u_wart - 0.5) * 0.20 * tip_t; // up to +-6 deg
        float lean_az = u_speckle * 6.2831853;
        vec2 lean_dir = vec2(cos(lean_az), sin(lean_az));
        float proj = dot(local_v.xz, lean_dir);
        float cl = cos(lean_ang);
        float sl = sin(lean_ang);
        float new_y = local_v.y * cl - proj * sl;
        float delta_p = (local_v.y * sl + proj * cl) - proj;
        local_v.y = new_y;
        local_v.xz += lean_dir * delta_p;
        float n_proj = dot(local_n.xz, lean_dir);
        float new_ny = local_n.y * cl - n_proj * sl;
        float delta_np = (local_n.y * sl + n_proj * cl) - n_proj;
        local_n.y = new_ny;
        local_n.xz += lean_dir * delta_np;
        local_n = normalize(local_n);
    }

    // 3. Growth unfurling (organ kits): UV2.y tip_t rolls the blade around its longitudinal axis
    //    while immature, opening to full spread as signed instance maturity (v_custom.x) rises.
    if (unfurl_mode == 1 && part_tag < 0.5 && !is_slime) {
        float maturity = clamp(abs(v_custom.x), 0.0, 1.0);
        float unfurl = smoothstep(0.05, 0.85, maturity);
        float roll_ang = (1.0 - unfurl) * tip_t * 0.65; // gentle natural unfurl
        float cr = cos(roll_ang);
        float sr = sin(roll_ang);
        // Kit blades grow along local -Z: roll around the Z (longitudinal) axis.
        local_v.xy = vec2(local_v.x * cr - local_v.y * sr, local_v.x * sr + local_v.y * cr);
        local_n.xy = vec2(local_n.x * cr - local_n.y * sr, local_n.x * sr + local_n.y * cr);
        local_v.x *= mix(0.65, 1.0, unfurl);
        local_v.z += (1.0 - unfurl) * tip2 * 0.015;
    }

    if (!is_slime && part_tag < 0.5) {
        local_v.y -= (1.0 - turgor) * 0.045 * tip2;
    }

    vec3 world_pos = (MODEL_MATRIX * vec4(local_v, 1.0)).xyz;
    vec3 world_nrm = normalize(MODEL_NORMAL_MATRIX * local_n);

    if (enable_terrain_conform) {
        float h_local = sample_terrain_y(world_pos.xz);
        float eps = 0.125;
        float dh_dx = (sample_terrain_y(world_pos.xz + vec2(eps, 0.0)) - sample_terrain_y(world_pos.xz - vec2(eps, 0.0))) / (2.0 * eps);
        float dh_dz = (sample_terrain_y(world_pos.xz + vec2(0.0, eps)) - sample_terrain_y(world_pos.xz - vec2(0.0, eps))) / (2.0 * eps);
        vec3 terrain_nrm = normalize(vec3(-dh_dx, 1.0, -dh_dz));

        bool is_ground_rooted = (v_custom.x >= 0.0) && (ground_conform_mode != 2);
        if (is_ground_rooted) {
            float h_root = sample_terrain_y(inst_origin.xz);
            float delta_h = h_local - h_root;
            float local_h = max(local_v.y, 0.0);
            float radial_d = length(world_pos.xz - inst_origin.xz);

            if (ground_conform_mode == 0) {
                world_pos.y += delta_h;
                world_nrm = normalize(vec3(world_nrm.x - world_nrm.y * dh_dx, world_nrm.y, world_nrm.z - world_nrm.y * dh_dz));
                // Adjacent stem and organ vertices must receive the same ground lift.
                float support_mask = smoothstep(-0.005, 0.015, v_local_pos.y);
                float floor_y = h_local + ground_clearance;
                float k = support_cushion;
                float h_s = max(k - abs(world_pos.y - floor_y), 0.0) / k;
                float supported_y = max(world_pos.y, floor_y) + h_s * h_s * k * 0.25;
                world_pos.y += (supported_y - world_pos.y) * support_mask;
            } else {
                float base_w = exp(-local_h / max(0.08, basal_conform_height));
                world_pos.y += delta_h * base_w;
                world_nrm = normalize(vec3(world_nrm.x - world_nrm.y * dh_dx * base_w, world_nrm.y, world_nrm.z - world_nrm.y * dh_dz * base_w));

                float away_from_root = clamp(smoothstep(0.025, 0.085, local_h) + smoothstep(root_anchor_radius * 0.85, root_anchor_radius + 0.08, radial_d), 0.0, 1.0);
                float above_soil = smoothstep(0.004, 0.032, v_local_pos.y);
                float support_mask = away_from_root * above_soil;
                float floor_y = h_local + ground_clearance;
                float k = support_cushion;
                float h_s = max(k - abs(world_pos.y - floor_y), 0.0) / k;
                float supported_y = max(world_pos.y, floor_y) + h_s * h_s * k * 0.25;
                float lift = (supported_y - world_pos.y) * support_mask;
                world_pos.y += lift;
                float support_blend = clamp(lift / max(0.02, k), 0.0, 1.0) * 0.55;
                world_nrm = normalize(mix(world_nrm, terrain_nrm, support_blend));
            }
        } else {
            float floor_y = h_local + 0.008;
            float k = 0.025;
            float h_s = max(k - abs(world_pos.y - floor_y), 0.0) / k;
            float supported_y = max(world_pos.y, floor_y) + h_s * h_s * k * 0.25;
            world_pos.y = mix(world_pos.y, supported_y, smoothstep(0.0, 0.02, floor_y - world_pos.y + k));
        }

        VERTEX = (inverse(MODEL_MATRIX) * vec4(world_pos, 1.0)).xyz;
        NORMAL = normalize(transpose(mat3(MODEL_MATRIX)) * world_nrm);
    } else {
        VERTEX = local_v;
        NORMAL = local_n;
    }

    v_world_pos = world_pos;
}

void fragment() {
    if (hex_apothem < 100.0) {
        float hex_d = max(abs(v_world_pos.z), 0.8660254037844386 * abs(v_world_pos.x) + 0.5 * abs(v_world_pos.z)) - hex_apothem;
        if (hex_d > 0.005) {
            discard;
        }
    }

    if (!FRONT_FACING) {
        NORMAL = -NORMAL;
    }

    float part_tag = v_uv2.x;
    float senescence = clamp(v_custom.z, 0.0, 1.0);
    float u_wart = v_traits.x;
    float u_scar = v_traits.y;
    float u_speckle = v_traits.z;
    float u_warp = v_traits.w;

    float joint_ao = clamp(v_color.r, 0.18, 1.0);
    float anat_tag = v_color.g;
    float wart_mask = clamp(v_color.b, 0.0, 1.0);
    float sub_id = v_color.a;
    float pig = (u_speckle - 0.5) * 0.12 + (sub_id - 0.5) * 0.08;

    vec2 uv_sample = is_tileable ? fract(v_uv) : clamp(v_uv, vec2(0.001), vec2(0.999));
    vec3 seed_off = vec3(u_wart * 13.1, u_scar * 9.7, u_speckle * 17.3);
    vec3 tissue_pos = v_local_pos + vec3(sub_id * 0.37, sub_id * 0.91, -sub_id * 0.57);

    // Distance-fade expensive 3D Worley & fine micro-bump beyond 2.4..4.8m camera distance for GTX 1080 frame times
    float cam_dist = length(VERTEX);
    float detail_fade = 1.0 - smoothstep(2.4, 4.8, cam_dist);
    float pigment_fade = 1.0 - smoothstep(4.0, 7.0, cam_dist);
    float pigment_patch = pigment_fade > 0.01 ? vnoise3(tissue_pos * 18.0 + seed_off) : 0.5;

    if (!is_slime && part_tag > 2.5) {
        // Tertiary dusty, hairy, or chalky organs (flowers, trichome filaments, spore tassels, split husks)
        vec3 p3 = v_local_pos * 32.0 + seed_off + vec3(sub_id * 6.3);
        float n_macro = detail_fade > 0.01 ? vnoise3(p3 * 0.65) : 0.5;
        float n_fine = detail_fade > 0.01 ? vnoise3(p3 * 3.4) : 0.5;

        vec3 col = clamp(tertiary_color * (0.86 + 0.26 * n_macro + 0.14 * (sub_id - 0.5)), vec3(0.04), vec3(0.92));
        float dusty = smoothstep(0.45, 0.85, n_fine) * 0.22 * detail_fade;
        col = mix(col, mix(col, vec3(0.84, 0.82, 0.78), 0.55), dusty);

        float ndotv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
        float fuzz_rim = pow(1.0 - ndotv, 2.1) * tertiary_fuzz;
        vec3 fuzz_highlight = mix(tertiary_color * 1.35 + vec3(0.14), vec3(0.86, 0.84, 0.80), 0.45);
        col = mix(col, fuzz_highlight, fuzz_rim * 0.52);

        if (detail_fade > 0.01) {
            float micro_h = (n_fine - 0.5) * 0.0014 * detail_fade;
            NORMAL = bump_from_height(normalize(NORMAL), VERTEX, micro_h);
        }

        ALBEDO = clamp(col, vec3(0.04), vec3(0.94));
        ROUGHNESS = clamp(tertiary_roughness + (n_fine - 0.5) * 0.08, 0.55, 0.98);
        SPECULAR = 0.04;
        CLEARCOAT = 0.0;
        BACKLIGHT = col * 0.22;
        AO = clamp(joint_ao * (0.82 + 0.18 * n_macro), 0.28, 1.0);
        AO_LIGHT_AFFECT = 0.72;
    } else if (is_slime || (part_tag > 1.5 && !has_secondary_tex)) {
        // Non-leaf specialized organs: galls, bladders, dew lenses, resin droplets, pods, spore heads, veils
        bool is_translucent = (!is_slime && secondary_roughness < 0.18);
        vec2 org_uv = v_uv * 2.5;
        vec3 p3 = v_local_pos * 28.0 + seed_off + vec3(sub_id * 5.7);
        float n_macro = detail_fade > 0.01 ? vnoise3(p3 * 0.55) : 0.5;
        float n_fine = detail_fade > 0.01 ? vnoise3(p3 * 2.4) : 0.5;

        vec3 base_col = clamp(secondary_color * (0.90 + 0.22 * (sub_id - 0.5) + 0.14 * (u_speckle - 0.5)), vec3(0.04), vec3(0.92));

        if (is_translucent) {
            // Translucent/refractive dew lenses, mist beads, amber resin teardrops & tank water meniscus:
            // Separate warm amber resin (r > b) from cool clear water/glass beads (b >= r) so resin NEVER mixes pink!
            vec3 n_v = normalize(NORMAL);
            vec3 v_v = normalize(VIEW);
            float ndotv = clamp(dot(n_v, v_v), 0.0, 1.0);
            float fresnel = pow(1.0 - ndotv, 4.2);
            float caustic_core = pow(ndotv, 3.2) * (0.55 + 0.45 * n_macro);
            bool is_amber_resin = (secondary_color.r > secondary_color.b + 0.12);

            if (is_amber_resin) {
                // Deep translucent caramelized honey-amber resin tears with warm golden internal glow
                vec3 deep_amber = vec3(0.11, 0.028, 0.003);
                vec3 warm_honey = vec3(0.74, 0.28, 0.018);
                vec3 rim_gold = vec3(0.42, 0.16, 0.02);
                vec3 col = mix(deep_amber, warm_honey * 0.55, caustic_core * 0.65);
                col = mix(col, rim_gold, fresnel * 0.55);
                float micro_spec = smoothstep(0.76, 0.92, n_fine) * (0.3 + 0.7 * u_speckle) * detail_fade;
                col = mix(col, vec3(0.88, 0.48, 0.08), micro_spec * 0.24);

                ALBEDO = clamp(col, vec3(0.02, 0.005, 0.001), vec3(0.48, 0.22, 0.04));
                ROUGHNESS = clamp(0.045 + 0.035 * n_fine, 0.035, 0.095);
                SPECULAR = 0.92;
                METALLIC = 0.04;
                CLEARCOAT = 1.0;
                CLEARCOAT_ROUGHNESS = 0.03;
                BACKLIGHT = vec3(0.72, 0.28, 0.02) * (0.28 + 0.34 * caustic_core);
                EMISSION = vec3(0.46, 0.15, 0.01) * (0.04 + 0.12 * caustic_core);
                AO = clamp(0.82 + 0.18 * joint_ao, 0.55, 1.0);
            } else {
                // Crystal-clear dark-centered refractive water/glass beads (near-zero opaque diffuse teal; razor-glossy Fresnel rim & lower internal caustic!)
                float fresnel_sharp = pow(1.0 - ndotv, 5.2);
                float inclusions = smoothstep(0.68, 0.88, n_fine) * pigment_patch * detail_fade;
                // View-space vertical component simulates refracted overhead light focusing in the lower belly of a clear drop
                vec3 world_n_est = normalize((INV_VIEW_MATRIX * vec4(n_v, 0.0)).xyz);
                float lower_caustic = (1.0 - smoothstep(-0.72, -0.05, world_n_est.y)) * pow(ndotv, 1.4) * (0.65 + 0.35 * n_macro);

                vec3 deep_clear = vec3(0.018, 0.036, 0.042);
                vec3 edge_tint = mix(vec3(0.055, 0.088, 0.096), base_col * 0.16, 0.40);
                vec3 col = mix(deep_clear, edge_tint, fresnel_sharp * 0.85 + inclusions * 0.14);

                ALBEDO = col;
                ROUGHNESS = clamp(0.014 + 0.016 * n_fine, 0.012, 0.032);
                SPECULAR = 1.0;
                METALLIC = 0.04;
                CLEARCOAT = 1.0;
                CLEARCOAT_ROUGHNESS = 0.012;
                BACKLIGHT = vec3(0.14, 0.22, 0.24) * (0.18 + 0.55 * lower_caustic);
                // Crisp narrow ice-clear Fresnel rim + subtle focused lower-belly refracted caustic (never milky cyan diffuse!)
                EMISSION = vec3(0.32, 0.44, 0.46) * (fresnel_sharp * 0.40 + lower_caustic * 0.30);
                AO = clamp(0.86 + 0.14 * joint_ao, 0.60, 1.0);
            }
        } else {
            // Corky galls, drupelets, seed capsules, scaly cones, lacy veils, waxy tallow beads & silky petals
            float petal_soft = 1.0 - smoothstep(0.06, 0.28, wart_mask);
            float pulse = is_slime ? (0.80 + 0.20 * sin(TIME * 2.4 + v_world_pos.x * 28.0 + v_world_pos.z * 24.0)) : 1.0;
            float wart_dome = 0.0;
            float wart_collar = 0.0;
            if (detail_fade > 0.01 && wart_mask > 0.05 && !is_slime) {
                vec3 wp_org = v_local_pos * vec3(42.0, 52.0, 42.0) + seed_off + vec3(sub_id * 11.1) + vec3((n_macro - 0.5) * 1.35);
                vec2 w_wart = worley3(wp_org);
                float cell_rad = mix(0.20, 0.36, w_wart.y);
                float wart_intensity = wart_mask * (0.30 + 0.78 * u_wart) * (0.65 + 0.70 * sub_id) * detail_fade;
                wart_dome = (1.0 - smoothstep(0.04, cell_rad, w_wart.x)) * step(0.52, w_wart.y) * clamp(wart_intensity, 0.0, 1.0);
                wart_collar = (1.0 - smoothstep(cell_rad, cell_rad + 0.12, w_wart.x)) * smoothstep(cell_rad * 0.45, cell_rad, w_wart.x) * step(0.52, w_wart.y) * clamp(wart_intensity, 0.0, 0.85);
            }

            // Multi-scale organic speckling, rust/ochre freckles & chalky bloom (softened on smooth petals)
            float speckle_raw = smoothstep(0.61 - 0.14 * u_speckle, 0.80, n_fine) * smoothstep(0.24, 0.71, n_macro) * detail_fade * (1.0 - 0.78 * petal_soft);
            float dry_skin = smoothstep(0.57, 0.77, pigment_patch) * pigment_fade * (1.0 - 0.78 * petal_soft);
            vec3 freckle_col = base_col * mix(vec3(0.54, 0.37, 0.25), vec3(0.77, 0.59, 0.38), u_warp);
            vec3 cork_crest = mix(base_col * 1.24 + vec3(0.06, 0.05, 0.03), vec3(0.76, 0.72, 0.60), 0.28);

            vec3 col = is_slime ? vec3(0.48, 0.24, 0.03) * pulse : base_col * (0.88 + 0.24 * n_macro) * mix(1.0, 0.84 + 0.32 * pigment_patch, pigment_fade);
            // Subtle vertical tip_t gradient & moist organic sheen breakup so lacy veils/petals avoid uniform CG plastic
            float tip_t_org = clamp(v_uv2.y, 0.0, 1.0);
            float ndotv_org = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
            if (!is_slime) {
                col = mix(col, col * vec3(1.10, 1.08, 1.04) + vec3(0.03), tip_t_org * 0.22);
                col = mix(col, col * 1.14 + vec3(0.02), pow(1.0 - ndotv_org, 3.0) * petal_soft * 0.28);
            }
            col = mix(col, freckle_col, speckle_raw * 0.62);
            col = mix(col, sqrt(max(col, vec3(0.0))) * 0.73, dry_skin * (0.12 + 0.23 * u_wart));
            col = mix(col, col * 0.68, wart_collar * 0.50);
            col = mix(col, cork_crest, wart_dome * 0.45);

            // Subtle waxy/chalky bloom variation per individual organ via sub_id
            float bloom = smoothstep(0.55, 0.95, sub_id) * smoothstep(0.35, 0.75, n_macro) * 0.16 * (1.0 - 0.60 * petal_soft);
            col = mix(col, vec3(0.78, 0.79, 0.72), bloom);

            float org_rgh = secondary_roughness;
            if (has_organ_pbr && !is_slime) {
                NORMAL_MAP = texture(organ_normal_tex, org_uv).rgb;
                NORMAL_MAP_DEPTH = mix(0.78, 0.14, petal_soft) * mix(0.45, 1.0, detail_fade);
                float r_tex = texture(organ_roughness_tex, org_uv).r;
                org_rgh = clamp(mix(secondary_roughness, r_tex, mix(0.34, 0.10, petal_soft)), 0.14, 0.96);
                col *= mix(0.90, 1.10, mix(r_tex, 1.0, petal_soft * 0.65));
            }
            org_rgh = clamp(org_rgh + wart_dome * 0.22 + speckle_raw * 0.13 + bloom * 0.30 + dry_skin * 0.18, 0.14, 0.96);

            if (detail_fade > 0.01) {
                float micro_h = (wart_dome * 0.0040 - wart_collar * 0.0014 + (n_fine - 0.5) * 0.0010) * detail_fade * (1.0 - 0.75 * petal_soft);
                NORMAL = bump_from_height(normalize(NORMAL), VERTEX, micro_h);
            }

            float gleam = secondary_clearcoat > 0.55 ? smoothstep(0.50, 0.95, secondary_clearcoat) : 0.0;
            ALBEDO = clamp(col, vec3(0.04), mix(vec3(0.92), vec3(0.98), gleam));
            ROUGHNESS = is_slime ? 0.14 : org_rgh;
            SPECULAR = is_slime ? 0.65 : mix(mix(0.34, 0.06, org_rgh), 0.86, gleam);
            CLEARCOAT = is_slime ? 0.85 : mix(org_rgh < 0.26 ? 0.38 : 0.0, secondary_clearcoat, gleam);
            CLEARCOAT_ROUGHNESS = mix(0.16, 0.045, gleam);
            EMISSION = is_slime ? col * 0.12 : vec3(0.0);
            BACKLIGHT = is_slime ? vec3(0.0) : col * mix(mix(org_rgh < 0.26 ? 0.34 : 0.22, 0.42, petal_soft), 0.52, gleam);
            AO = clamp(joint_ao * (0.84 + 0.16 * n_macro - wart_collar * 0.12), 0.28, 1.0);
            AO_LIGHT_AFFECT = 0.72;
        }
    } else if (part_tag > 0.5 && part_tag < 1.5) {
        // Woody stems, culms, petioles, stipes, caudices, rhizomes, nodal collars & root crowns
        vec2 stem_uv = vec2(v_uv.x, v_uv.y * 2.8 + sub_id);
        float wood = smoothstep(0.34, 0.58, anat_tag) * stem_woodiness;
        float node_tissue = smoothstep(0.61, 0.78, anat_tag);
        vec3 p3 = v_local_pos * 24.0 + seed_off;
        float n_macro = detail_fade > 0.01 ? vnoise3(p3 * 0.65) : 0.5;
        float n_fine = detail_fade > 0.01 ? vnoise3(p3 * 3.2) : 0.5;

        vec3 base_stem_col = is_merged_stems ? v_color.rgb : stem_color;
        if (is_merged_stems) wood = clamp(v_color.a, 0.0, 1.0);
        // Lift base stem value curve out of charcoal-black into believable warm wood/olive/cork/stipe ranges
        vec3 lifted_stem = mix(base_stem_col, sqrt(max(base_stem_col, vec3(0.01))) * 0.78, 0.32);
        vec3 col = clamp(lifted_stem + vec3(pig * 0.28, pig * 0.34, -pig * 0.18), vec3(0.11, 0.09, 0.065), vec3(0.88));
        float rgh = mix(0.48, 0.79, wood) - ambient_wetness * mix(0.15, 0.08, wood);
        col *= mix(1.0, 0.84 + 0.32 * pigment_patch, pigment_fade);

        if (has_stem_pbr && wood > 0.01) {
            vec3 b_alb = texture(stem_albedo_tex, stem_uv).rgb;
            vec3 b_avg = textureLod(stem_albedo_tex, vec2(0.5), 8.0).rgb;
            float b_avg_lum = max(dot(b_avg, vec3(0.2126, 0.7152, 0.0722)), 0.12);
            vec3 b_rel = clamp(b_alb / b_avg_lum, vec3(0.62), vec3(1.38));
            col = clamp(col * mix(vec3(1.0), b_rel, 0.54 * wood), vec3(0.10, 0.085, 0.06), vec3(0.90));
            NORMAL_MAP = texture(stem_normal_tex, stem_uv).rgb;
            NORMAL_MAP_DEPTH = 0.88 * wood * mix(0.50, 1.0, detail_fade);
            rgh = clamp(mix(rgh, texture(stem_roughness_tex, stem_uv).r, 0.42 * wood), 0.32, 0.96);
        }

        float is_woody = wood;

        // 1. Irregular domain-warped organic warts & horizontal bark lenticels (never uniform polka dots!)
        float wart_dome = 0.0;
        float wart_ring = 0.0;
        float bark_crack = 0.0;
        float scar_callus = node_tissue * (0.32 + 0.34 * pigment_patch);
        float stem_fiber = 0.0;
        float freckle = 0.0;
        float lichen_patch = 0.0;

        if (detail_fade > 0.01) {
            if (wart_mask > 0.05) {
                // Anisotropic stretch (wider horizontally like real woody lenticels) + domain warp breaks circular polka-dots!
                vec3 warp_v = vec3(n_macro - 0.5, (n_fine - 0.5) * 0.6, 0.5 - n_macro) * 1.45;
                vec3 wp_stem = v_local_pos * vec3(32.0, 58.0, 32.0) + seed_off + vec3(sub_id * 7.3) + warp_v;
                vec2 w_wart = worley3(wp_stem);
                float cell_rad = mix(0.16, 0.32, w_wart.y);
                float wart_drive = wart_mask * (0.28 + 0.75 * u_wart) * (0.62 + 0.72 * sub_id) * detail_fade;
                float sparse_ok = step(0.56, w_wart.y);
                wart_dome = (1.0 - smoothstep(0.04, cell_rad, w_wart.x)) * sparse_ok * clamp(wart_drive, 0.0, 0.95);
                wart_ring = (1.0 - smoothstep(cell_rad, cell_rad + 0.11, w_wart.x)) * smoothstep(cell_rad * 0.42, cell_rad, w_wart.x) * sparse_ok * clamp(wart_drive, 0.0, 0.85);
            }

            // 2. Leaf Scars, Nodal Callus Rings & Longitudinal Bark Fissures
            // Lengthwise fibers follow the tube, including arching or horizontal stems.
            vec2 fiber_uv = vec2(fract(v_uv.x), v_uv.y);
            float angle = fiber_uv.x * 6.2831853;
            float grain = vnoise3(vec3(cos(angle) * 3.6, sin(angle) * 3.6, fiber_uv.y * 0.65) + seed_off);
            bark_crack = smoothstep(0.65, 0.85, grain) * wood * detail_fade;
            stem_fiber = (grain - 0.5) * (1.0 - wood) * detail_fade;
            scar_callus *= 0.72 + n_macro * 0.56;

            // 3. Organic Speckling & Lichen/Chalk Crusts
            freckle = smoothstep(0.64 - 0.12 * u_speckle, 0.81, n_fine) * smoothstep(0.23, 0.71, pigment_patch) * detail_fade;
            lichen_patch = smoothstep(0.72, 0.88, vnoise3(v_local_pos * 18.0 + seed_off * 1.3)) * is_woody * u_speckle * detail_fade;
        }

        float basal_moss = is_merged_stems ? 0.0 : (1.0 - smoothstep(0.02, 0.25, v_uv2.y)) * smoothstep(0.36, 0.72, n_macro) * (0.40 + 0.45 * ambient_wetness);

        // Compose organic stem coloration (gentle proportional shading so pale fungal stipes stay pale waxy, never black-spotted!)
        vec3 cork_col = mix(col * 1.24 + vec3(0.04, 0.035, 0.022), vec3(0.56, 0.50, 0.39), 0.20 * is_woody);
        vec3 scar_col = col * vec3(0.76, 0.70, 0.62);
        vec3 lichen_col = vec3(0.54, 0.60, 0.47);
        vec3 moss_col = vec3(0.22, 0.34, 0.16);

        col *= 0.88 + 0.24 * n_macro + stem_fiber * 0.18;
        col = mix(col, col * 0.66, bark_crack * 0.50);
        col = mix(col, scar_col, scar_callus * 0.42);
        col = mix(col, col * vec3(0.71, 0.55, 0.40), freckle * 0.58);
        col = mix(col, col * mix(0.84, 0.68, is_woody), wart_ring * 0.36);
        col = mix(col, cork_col, wart_dome * 0.42);
        col = mix(col, lichen_col, lichen_patch * 0.42);
        col = mix(col, moss_col, basal_moss * 0.52);

        // Gentle wetness darkening (clamped so stems remain readable)
        col *= mix(1.0, 0.82, ambient_wetness * 0.45);
        rgh = clamp(rgh + wart_dome * 0.16 + lichen_patch * 0.16 + basal_moss * 0.14 - scar_callus * 0.10, 0.28, 0.96);

        // Screen-space micro-bump from warts, fissures & leaf scars (distance-faded)
        if (detail_fade > 0.01) {
            float micro_h = (wart_dome * 0.0036 - wart_ring * 0.0012 - bark_crack * 0.0026 + scar_callus * 0.0013 + stem_fiber * 0.0012 + (n_fine - 0.5) * 0.0008) * detail_fade;
            NORMAL = bump_from_height(normalize(NORMAL), VERTEX, micro_h);
        }

        ALBEDO = clamp(col, vec3(0.085, 0.072, 0.054), vec3(0.90));
        ROUGHNESS = rgh;
        SPECULAR = mix(0.14, 0.06, rgh);
        AO = clamp(joint_ao * mix(0.72, 1.0, smoothstep(0.0, 0.22, v_uv2.y)) * (1.0 - bark_crack * 0.20 - wart_ring * 0.10), 0.26, 1.0);
        AO_LIGHT_AFFECT = 0.68;
    } else {
        // Leaves, fronds, blades, fungal caps & textured cushions
        bool use_sec = (part_tag > 1.5 && has_secondary_tex);
        vec4 alb_a = use_sec ? texture(secondary_albedo_tex, uv_sample) : texture(albedo_alpha_tex, uv_sample);
        if (use_alpha_scissor && alb_a.a < 0.45) {
            discard;
        }

        vec3 n_map = use_sec ? texture(secondary_normal_tex, uv_sample).rgb : texture(normal_tex, uv_sample).rgb;
        vec4 orm = use_sec ? texture(secondary_orm_tex, uv_sample) : texture(orm_thickness_tex, uv_sample);

        vec3 col = alb_a.rgb * leaf_albedo_tint;
        col = clamp(col + vec3(pig * 0.22, pig * 0.36, -pig * 0.14), vec3(0.02), vec3(0.92));

        // Distance-faded per-instance & per-sub-organ organic mottling / subtle speckling on blades & caps
        if (detail_fade > 0.01) {
            float leaf_mottle = vnoise3(v_local_pos * 22.0 + seed_off + vec3(sub_id * 6.1));
            float leaf_speck = smoothstep(0.72 - 0.12 * u_speckle, 0.90, vnoise3(v_local_pos * 54.0 + seed_off));
            col *= mix(1.0, 0.91 + 0.18 * leaf_mottle, detail_fade);
            col = mix(col, col * vec3(0.84, 0.76, 0.58), leaf_speck * (0.24 + 0.16 * senescence) * detail_fade);

            // On tileable sculptural organs/caps/cushions (is_tileable == true), also apply subtle wart/bump variation
            if (is_tileable && wart_mask > 0.15) {
                vec2 w_cap = worley3(v_local_pos * 36.0 + seed_off);
                float cap_wart = (1.0 - smoothstep(0.05, 0.30, w_cap.x)) * step(0.50, w_cap.y) * wart_mask * (0.35 + 0.65 * u_wart) * detail_fade;
                col = mix(col, col * 1.16 + vec3(0.04, 0.035, 0.02), cap_wart * 0.38);
                NORMAL = bump_from_height(normalize(NORMAL), VERTEX, cap_wart * 0.0028);
            }
        }

        // Abaxial (underside) subtly paler & warmer
        if (!FRONT_FACING) {
            col = mix(col, col * vec3(1.10, 1.12, 0.96), 0.38);
        }
        col = mix(col, col * vec3(1.15, 0.90, 0.52), senescence * 0.55);
        col *= mix(1.0, 0.80, ambient_wetness * 0.38);

        col *= mix(1.0, 0.86 + 0.28 * pigment_patch, pigment_fade);
        float rough = clamp(orm.g * roughness_scale + (pigment_patch - 0.5) * 0.12 * pigment_fade, 0.18, 0.96);
        if (leaf_velvet > 0.01) {
            float ndotv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
            float velvet_rim = pow(1.0 - ndotv, 2.3) * leaf_velvet;
            col = clamp(col + (col * 0.44 + vec3(0.03, 0.06, 0.02)) * velvet_rim, vec3(0.02), vec3(0.96));
            rough = max(rough, mix(0.18, 0.82, leaf_velvet));
        }
        if (cuticle_clearcoat >= 0.06) {
            rough = mix(rough, max(0.18, rough * 0.72), ambient_wetness * 0.42);
        }

        ALBEDO = col;
        NORMAL_MAP = n_map;
        NORMAL_MAP_DEPTH = 1.20;
        ROUGHNESS = rough;
        SPECULAR = specular_strength * (1.0 - rough * 0.70);
        CLEARCOAT = cuticle_clearcoat < 0.06 ? 0.0 : mix(cuticle_clearcoat * 0.18, cuticle_clearcoat * 0.50, ambient_wetness);
        CLEARCOAT_ROUGHNESS = mix(0.46, 0.26, ambient_wetness);

        float thick = orm.a;
        BACKLIGHT = mix(col, backlight_tint, 0.30) * (1.0 - thick * 0.55) * backlight_strength * (1.0 - senescence * 0.5);
        AO = clamp(orm.r * joint_ao * mix(0.68, 1.0, smoothstep(0.0, 0.22, v_uv2.y)), 0.24, 1.0);
        AO_LIGHT_AFFECT = 0.70;
    }
}
