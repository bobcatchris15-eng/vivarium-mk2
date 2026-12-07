shader_type spatial;

uniform sampler2D rock_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D rock_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D rock_roughness : filter_linear_mipmap, repeat_enable;

uniform sampler2D moss_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D moss_normal : hint_normal, filter_linear_mipmap, repeat_enable;

uniform sampler2D colony_field_tex : filter_linear, repeat_disable; // R=moss, G=lichen, B=moisture
uniform sampler2D water_depth_tex : filter_linear, repeat_disable, hint_default_black;

uniform float rock_uv_scale = 1.15;
uniform float island_diameter_m = 8.0;
uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.25;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying vec4 v_vcol;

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
    for (int i = 0; i < 3; i++) {
        v += a * vnoise(p);
        p = p * 2.03 + vec2(13.7, 23.9);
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
    v_vcol = COLOR;
}

void fragment() {
    // Offset triplanar sampling slightly per rock seed so adjacent boulders never tile identically
    vec3 seed_off = vec3(v_vcol.a * 3.7, v_vcol.a * 1.9, v_vcol.a * 5.3);
    vec3 sample_pos = v_world_pos + seed_off;

    vec3 col = sample_triplanar_rgb(rock_albedo, sample_pos, v_world_normal, rock_uv_scale);
    vec3 n_map = sample_triplanar_rgb(rock_normal, sample_pos, v_world_normal, rock_uv_scale);
    float rough = sample_triplanar_rgb(rock_roughness, sample_pos, v_world_normal, rock_uv_scale).r;
    rough = clamp(rough, 0.52, 0.94);

    // Subtle per-rock mineral tone variation from baked RockSeed (v_vcol.a)
    float tone_shift = mix(0.86, 1.14, v_vcol.a);
    col *= vec3(tone_shift, mix(0.92, 1.06, v_vcol.a), mix(0.96, 0.88, v_vcol.a));

    // Baked CreviceAO (R) & chipped ridge EdgeWear (G)
    float ao = mix(0.56, 1.05, clamp(v_vcol.r, 0.0, 1.0));
    col *= ao;
    float edge_wear = clamp(v_vcol.g, 0.0, 1.0);
    col = mix(col, col * 1.18 + vec3(0.03), edge_wear * 0.42);

    // Live colony_field_tex moss & lichen on upward-facing rock shelves (N.y > 0.50)
    vec2 sim_uv = clamp(v_world_pos.xz / max(island_diameter_m, 1.0) + 0.5, vec2(0.0), vec2(1.0));
    vec4 col_data = texture(colony_field_tex, sim_uv);
    float water_depth_cm = texture(water_depth_tex, sim_uv).r * 10.0;

    float up_allow = smoothstep(0.50, 0.80, v_world_normal.y);
    float moss_n = fbm(v_world_pos.xz * 7.5 + vec2(v_vcol.a * 11.0, 2.3));
    float moss_cov = smoothstep(0.22, 0.58, col_data.r + (moss_n - 0.5) * 0.45) * up_allow * (1.0 - smoothstep(0.05, 0.25, water_depth_cm));
    float lichen_cov = smoothstep(0.26, 0.62, col_data.g + (moss_n - 0.5) * 0.50) * smoothstep(0.38, 0.72, v_world_normal.y) * (1.0 - smoothstep(0.05, 0.25, water_depth_cm));

    if (moss_cov > 0.01) {
        vec3 m_alb = sample_triplanar_rgb(moss_albedo, v_world_pos, v_world_normal, 2.4) * vec3(0.46, 0.68, 0.30);
        vec3 m_nrm = sample_triplanar_rgb(moss_normal, v_world_pos, v_world_normal, 2.4);
        col = mix(col, m_alb, moss_cov * 0.85);
        n_map = mix(n_map, m_nrm, moss_cov * 0.75);
        rough = mix(rough, 0.90, moss_cov * 0.75);
    }
    if (lichen_cov > 0.01) {
        vec3 l_alb = mix(col * vec3(1.12, 1.25, 0.86), vec3(0.32, 0.38, 0.22), 0.55);
        col = mix(col, l_alb, lichen_cov * 0.52);
        rough = mix(rough, 0.88, lichen_cov * 0.50);
    }

    // Live waterline darkening & glossy wet splash zone (submerged + up to ~4 cm above waterline)
    float wet_splash = smoothstep(0.01, 0.14, water_depth_cm);
    float capillary_wet = smoothstep(0.65, 0.98, col_data.b + ambient_wetness * 0.20) * smoothstep(0.85, 0.15, v_world_normal.y * 0.5 + 0.5);
    float rock_wet = clamp(max(wet_splash, capillary_wet * 0.65), 0.0, 1.0);
    col *= mix(1.0, 0.46, rock_wet);
    rough = mix(rough, mix(0.24, 0.36, 1.0 - wet_splash), rock_wet * 0.85);

    ALBEDO = col;
    NORMAL_MAP = n_map;
    ROUGHNESS = rough;
    SPECULAR = mix(0.18, 0.42, rock_wet);
}
