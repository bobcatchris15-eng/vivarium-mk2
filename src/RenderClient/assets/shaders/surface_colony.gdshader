shader_type spatial;

uniform sampler2D base_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D base_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D base_roughness : filter_linear_mipmap, repeat_enable;

uniform sampler2D moss_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D moss_normal : hint_normal, filter_linear_mipmap, repeat_enable;

uniform sampler2D rock_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D rock_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D rock_roughness : filter_linear_mipmap, repeat_enable;
uniform float rock_min_y_m = 1.25;
uniform float rock_slope_lo = 0.62;
uniform float rock_slope_hi = 0.82;
uniform float rock_uv_scale = 0.85;
uniform float island_diameter_m = 8.0;

uniform sampler2D colony_field_tex : filter_linear, repeat_disable; // R=moss, G=lichen, B=moisture, A=mineral_crust
uniform sampler2D physarum_tex : filter_linear, repeat_disable;     // R=slime vein intensity
uniform sampler2D overlay_field_tex : filter_linear, repeat_disable; // R=PAR, G=Moisture, B=Nitrogen
uniform sampler2D water_depth_tex : filter_linear, repeat_disable, hint_default_black;

uniform int overlay_mode = 0; // 0=Off, 1=PAR, 2=Moisture, 3=Nitrogen
uniform float uv_scale = 3.0;
uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.25;
uniform bool enable_colonies = true;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying float v_is_rim_wall;

float hash21(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 34.23);
    return fract(p.x * p.y);
}

float vnoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(hash21(i), hash21(i + vec2(1.0, 0.0)), u.x),
        mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), u.x),
        u.y);
}

float fbm(vec2 p) {
    float v = 0.0;
    float a = 0.5;
    for (int i = 0; i < 4; i++) {
        v += a * vnoise(p);
        p = p * 2.04 + vec2(17.3, 29.1);
        a *= 0.5;
    }
    return v;
}

vec3 sample_triplanar_rgb(sampler2D tex, vec3 wp, vec3 wn, float scale) {
    vec3 w = pow(abs(wn), vec3(4.0));
    w /= max(w.x + w.y + w.z, 1e-5);
    vec3 cx = texture(tex, wp.zy * scale).rgb;
    vec3 cy = texture(tex, wp.xz * scale).rgb;
    vec3 cz = texture(tex, wp.xy * scale).rgb;
    return cx * w.x + cy * w.y + cz * w.z;
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_is_rim_wall = COLOR.r;
}

void fragment() {
    vec2 tiled_uv = UV * uv_scale;
    vec2 rot_uv = vec2(tiled_uv.x * 0.80 - tiled_uv.y * 0.60, tiled_uv.x * 0.60 + tiled_uv.y * 0.80) * 0.37;
    vec3 base_col = mix(texture(base_albedo, tiled_uv).rgb, texture(base_albedo, rot_uv).rgb, 0.42);
    vec3 base_n = mix(texture(base_normal, tiled_uv).rgb, texture(base_normal, rot_uv).rgb, 0.42);
    float base_r = mix(texture(base_roughness, tiled_uv).r, texture(base_roughness, rot_uv).r, 0.42);

    vec3 col = base_col;
    vec3 n_map = base_n;
    float rough = clamp(base_r, 0.68, 0.96);
    float clearcoat = 0.0;

    // Map world XZ (-diameter/2..+diameter/2) to SimCore 2D grid UV (0..1)
    vec2 sim_uv = clamp(v_world_pos.xz / max(island_diameter_m, 1.0) + 0.5, vec2(0.0), vec2(1.0));
    vec4 col_data = texture(colony_field_tex, sim_uv);
    float moisture = clamp(col_data.b + ambient_wetness * 0.35, 0.0, 1.0);
    float water_depth_cm = texture(water_depth_tex, sim_uv).r * 10.0;
    float submerge = smoothstep(0.02, 0.18, water_depth_cm);

    bool is_cut_wall = v_is_rim_wall > 0.5;
    if (is_cut_wall) {
        // Multi-octave domain-warped geological strata seamlessly matching the dark warm bedrock underside (zero pale cake stripe!)
        float strata_t = clamp(UV.y, 0.0, 1.0);
        vec2 wall_p = vec2(v_world_pos.x * 1.4 + v_world_pos.z * 1.3, v_world_pos.y * 2.2);
        vec2 warp = vec2(fbm(wall_p * 1.5 + vec2(3.1, 7.4)), fbm(wall_p * 1.5 + vec2(9.2, 2.8))) - 0.5;
        float strata_warped = strata_t + warp.y * 0.24 + (fbm(wall_p * 3.8) - 0.5) * 0.09;
        float grain = fbm(wall_p * 7.5 + warp * 2.4);
        float fine_gravel = vnoise(wall_p * 26.0 + warp * 4.0);
        float fracture = smoothstep(0.64, 0.86, fbm(vec2(wall_p.x * 4.2 + warp.x * 3.5, wall_p.y * 9.0)));

        // Harmonized dark warm bedrock -> rich umber subsoil -> organic root-threaded topsoil
        vec3 bedrock = mix(vec3(0.060, 0.044, 0.032), vec3(0.118, 0.086, 0.058), grain) * (0.80 + 0.36 * fine_gravel);
        bedrock *= 1.0 - fracture * 0.55;
        vec3 subsoil = mix(vec3(0.072, 0.052, 0.036), vec3(0.138, 0.098, 0.064), grain) * (0.86 + 0.28 * fine_gravel);
        vec3 topsoil = mix(base_col * 0.64, vec3(0.115, 0.078, 0.048), 0.48) * (0.84 + 0.32 * grain);

        // Domain-warped organic root fibers (ZERO sin*cos polka dots!)
        vec2 root_p = wall_p * vec2(3.6, 2.4) + warp * 2.8;
        float r_ridge1 = abs(fbm(root_p * 2.2) - 0.52);
        float r_ridge2 = abs(fbm(root_p * 4.4 + vec2(5.1, 1.9)) - 0.49);
        float root_fiber = (1.0 - smoothstep(0.012, 0.042, r_ridge1)) * 0.72 + (1.0 - smoothstep(0.010, 0.032, r_ridge2)) * 0.45;
        float root_zone = smoothstep(0.42, 0.68, strata_warped);
        topsoil = mix(topsoil, vec3(0.32, 0.23, 0.14), clamp(root_fiber, 0.0, 1.0) * root_zone * 0.65);

        // Irregular organic mossy lip spilling sporadically over upper rim edge
        float top_moss = smoothstep(0.84, 0.99, strata_warped) * smoothstep(0.38, 0.72, grain);
        vec3 rim_moss = texture(moss_albedo, wall_p * 0.9).rgb * vec3(0.38, 0.54, 0.24);

        float t_sub = smoothstep(0.24, 0.46, strata_warped);
        float t_top = smoothstep(0.50, 0.72, strata_warped);
        col = mix(bedrock, subsoil, t_sub);
        col = mix(col, topsoil, t_top);
        col = mix(col, rim_moss, top_moss * 0.78);
        rough = mix(0.86, 0.92, t_top) - fracture * 0.05;
    } else if (enable_colonies) {
        // High-frequency multi-scale fBM edge erosion so 64x64 colony_field_tex patches read as ragged organic moss/lichen (zero blurry circles!)
        vec2 wp_xz = v_world_pos.xz;
        float brk_m = fbm(wp_xz * 8.4 + vec2(3.7, 9.1));
        float brk_f = vnoise(wp_xz * 26.0 + vec2(11.3, 4.9));
        float edge_n = (brk_m - 0.5) * 0.72 + (brk_f - 0.5) * 0.34;

        float moss_raw = col_data.r;
        float lichen_raw = col_data.g;
        float moss_cov = smoothstep(0.18, 0.54, moss_raw + edge_n * smoothstep(0.02, 0.34, moss_raw)) * (1.0 - submerge * 0.92);
        float lichen_cov = smoothstep(0.24, 0.58, lichen_raw + edge_n * 1.25 * smoothstep(0.03, 0.36, lichen_raw)) * (1.0 - submerge * 0.92);
        float crust = smoothstep(0.28, 0.74, col_data.a * 2.0 + (brk_f - 0.5) * 0.62) * moss_cov;

        vec3 moss_tex = texture(moss_albedo, tiled_uv * 1.4).rgb;
        vec3 moss_n = texture(moss_normal, tiled_uv * 1.4).rgb;
        vec3 moss_c = moss_tex * vec3(0.48, 0.72, 0.32) * (0.82 + 0.34 * brk_m);

        // True linear-space warm earthy mineral-moss tips (never chalky pale cyan-grey linear blowout!)
        moss_c = mix(moss_c, moss_tex * vec3(0.42, 0.44, 0.28), crust * 0.30);

        col = mix(col, moss_c, moss_cov * 0.88);
        n_map = mix(n_map, moss_n, moss_cov * 0.82);
        rough = mix(rough, 0.90, moss_cov * 0.75);

        // True linear-space textured olive-brown lichen thallus (modulated by moss_tex/normal so ZERO ghostly flat pale smears on dark soil!)
        vec3 lichen_c = mix(base_col * vec3(1.15, 1.35, 0.88), moss_tex * vec3(0.26, 0.34, 0.16), 0.68) * (0.78 + 0.40 * brk_f);
        col = mix(col, lichen_c, lichen_cov * 0.48);
        n_map = mix(n_map, moss_n, lichen_cov * 0.45);
        rough = mix(rough, 0.92, lichen_cov * 0.50);
    }

    // Triplanar stratified cliff rock faces on steep, elevated top-surface slopes
    if (!is_cut_wall) {
        float cliff_slope = 1.0 - smoothstep(rock_slope_lo, rock_slope_hi, v_world_normal.y);
        float cliff_height = smoothstep(rock_min_y_m, rock_min_y_m + 0.32, v_world_pos.y);
        float cliff_noise = (fbm(v_world_pos.xz * 2.8 + vec2(v_world_pos.y * 1.9, 4.1)) - 0.5) * 0.38;
        float rock_mask = smoothstep(0.28, 0.58, cliff_slope * cliff_height + cliff_noise * cliff_slope);
        if (rock_mask > 0.01) {
            vec3 r_alb = sample_triplanar_rgb(rock_albedo, v_world_pos, v_world_normal, rock_uv_scale);
            vec3 r_nrm = sample_triplanar_rgb(rock_normal, v_world_pos, v_world_normal, rock_uv_scale);
            float r_rgh = sample_triplanar_rgb(rock_roughness, v_world_pos, v_world_normal, rock_uv_scale).r;
            float strata = 0.86 + 0.24 * fbm(vec2(v_world_pos.y * 7.5 + cliff_noise * 2.0, v_world_pos.x * 0.9 + v_world_pos.z * 0.9));
            r_alb *= strata;
            float ledge_moss_allow = smoothstep(0.48, 0.72, v_world_normal.y);
            col = mix(col, r_alb, rock_mask * (1.0 - ledge_moss_allow * 0.35));
            n_map = mix(n_map, r_nrm, rock_mask * 0.90);
            rough = mix(rough, clamp(r_rgh, 0.55, 0.95), rock_mask);
        }
    }

    // Submerged riverbed converts visually to fine olive-umber silt & sand specks
    if (!is_cut_wall && submerge > 0.001) {
        float silt_tone = fbm(v_world_pos.xz * 7.5 + vec2(4.2, 8.7));
        float fine_grain = vnoise(v_world_pos.xz * 42.0 + vec2(1.9, 6.3));
        float pebble_specks = smoothstep(0.76, 0.92, vnoise(v_world_pos.xz * 58.0 + vec2(11.1, 3.4)));
        vec3 silt_col = mix(vec3(0.085, 0.075, 0.052), vec3(0.165, 0.142, 0.098), silt_tone) * (0.86 + 0.24 * fine_grain);
        silt_col = mix(silt_col, vec3(0.048, 0.042, 0.032), pebble_specks * 0.42);
        silt_col *= mix(1.0, 0.72, smoothstep(0.25, 3.0, water_depth_cm));
        col = mix(col, silt_col, submerge * 0.92);
        n_map = mix(n_map, vec3(0.5, 0.5, 1.0), submerge * 0.70);
        rough = mix(rough, 0.52, submerge * 0.80);
    }

    // Porous wetness physics: rich dark velvety damp humus without chrome glare!
    float wet_factor = smoothstep(0.42, 0.92, moisture);
    col *= mix(1.0, 0.50, wet_factor);
    rough = clamp(mix(rough, 0.66, wet_factor * 0.62), 0.64, 0.96);

    if (overlay_mode > 0) {
        vec3 ov = texture(overlay_field_tex, sim_uv).rgb;
        float val = overlay_mode == 1 ? ov.r : (overlay_mode == 2 ? ov.g : ov.b);
        vec3 heat = mix(vec3(0.08, 0.18, 0.55), vec3(0.95, 0.75, 0.12), clamp(val, 0.0, 1.0));
        col = mix(col, heat, 0.55);
    }

    ALBEDO = col;
    NORMAL_MAP = n_map;
    ROUGHNESS = rough;
    SPECULAR = mix(0.14, 0.18, wet_factor);
    CLEARCOAT = clearcoat;
}
