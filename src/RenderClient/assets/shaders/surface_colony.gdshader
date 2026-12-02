shader_type spatial;

uniform sampler2D base_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D base_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D base_roughness : filter_linear_mipmap, repeat_enable;

uniform sampler2D moss_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D moss_normal : hint_normal, filter_linear_mipmap, repeat_enable;

uniform sampler2D colony_field_tex : filter_linear, repeat_disable; // R=moss, G=lichen, B=moisture, A=mineral_crust
uniform sampler2D physarum_tex : filter_linear, repeat_disable;     // R=slime vein intensity
uniform sampler2D overlay_field_tex : filter_linear, repeat_disable; // R=PAR, G=Moisture, B=Nitrogen

uniform int overlay_mode = 0; // 0=Off, 1=PAR, 2=Moisture, 3=Nitrogen
uniform float uv_scale = 3.0;
uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.25;
uniform bool enable_colonies = true;

varying vec3 v_world_pos;
varying vec3 v_world_normal;

float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
    vec2 tiled_uv = UV * uv_scale;
    vec3 base_col = texture(base_albedo, tiled_uv).rgb;
    vec3 base_n = texture(base_normal, tiled_uv).rgb;
    float base_r = texture(base_roughness, tiled_uv).r;

    vec3 col = base_col;
    vec3 n_map = base_n;
    float rough = base_r;
    float clearcoat = 0.0;

    // Map world XZ (0..0.60m) to SimCore 2D grid UV
    vec2 sim_uv = clamp(v_world_pos.xz / 0.60, vec2(0.0), vec2(1.0));
    vec4 col_data = texture(colony_field_tex, sim_uv);
    float moisture = clamp(col_data.b + ambient_wetness * 0.35, 0.0, 1.0);

    bool is_cut_wall = abs(v_world_normal.y) < 0.35 && v_world_pos.y < 0.17;
    if (is_cut_wall) {
        // Layered vivarium substrate cross-section:
        // 0..1.8 cm = dark drainage LECA/gravel, 1.8..2.9 cm = charcoal/mesh band, 2.9 cm+ = damp fibrous humus
        float y_cm = v_world_pos.y * 100.0;
        float n_gravel = hash21(floor(v_world_pos.xz * 260.0 + vec2(y_cm * 12.0)));
        float n_strata = sin(v_world_pos.x * 24.0 + v_world_pos.z * 21.0) * 0.25;

        if (y_cm + n_strata < 1.8) {
            col = mix(vec3(0.09, 0.08, 0.07), vec3(0.22, 0.19, 0.16), n_gravel);
            rough = 0.55;
        } else if (y_cm + n_strata < 2.9) {
            col = mix(vec3(0.04, 0.04, 0.045), vec3(0.11, 0.11, 0.12), n_gravel);
            rough = 0.85;
        } else {
            col = mix(base_col * 0.72, vec3(0.16, 0.11, 0.07), 0.35);
            // Subtle pale root threads in upper humus layer
            float root_thread = smoothstep(0.96, 0.995, sin(v_world_pos.x * 85.0 + y_cm * 4.5) * cos(y_cm * 6.0 + v_world_pos.z * 70.0));
            col = mix(col, vec3(0.42, 0.36, 0.25), root_thread * 0.55);
            rough = 0.42;
        }
    } else if (enable_colonies) {
        float moss_cov = smoothstep(0.08, 0.65, col_data.r);
        float lichen_cov = smoothstep(0.10, 0.65, col_data.g);
        float crust = clamp(col_data.a * 2.5, 0.0, 1.0);

        vec3 moss_c = texture(moss_albedo, tiled_uv * 1.4).rgb * vec3(0.75, 0.95, 0.62);
        vec3 moss_n = texture(moss_normal, tiled_uv * 1.4).rgb;

        // Calcifying drip-moss chalky mineral tips
        moss_c = mix(moss_c, vec3(0.78, 0.80, 0.74), crust * 0.55);

        col = mix(col, moss_c, moss_cov * 0.88);
        n_map = mix(n_map, moss_n, moss_cov * 0.8);
        rough = mix(rough, 0.82, moss_cov * 0.7);

        // Turgor Bladder-Lichen olive-gray thallus
        vec3 lichen_c = vec3(0.28, 0.33, 0.22);
        col = mix(col, lichen_c, lichen_cov * 0.72);

        // Delicate glistening Physarum plasmodial veins (gated on moisture so arid soil stays dry)
        float slime = texture(physarum_tex, sim_uv).r;
        float fine_vein = 0.75 + 0.25 * sin(sim_uv.x * 180.0 + sin(sim_uv.y * 140.0) * 2.5);
        float slime_wet_gate = smoothstep(0.45, 0.72, moisture);
        float slime_mask = smoothstep(0.24, 0.65, slime * fine_vein) * slime_wet_gate;
        float pulse = 0.86 + 0.14 * sin(TIME * 2.2 + sim_uv.x * 22.0 + sim_uv.y * 16.0);
        vec3 slime_col = vec3(0.52, 0.30, 0.04) * pulse;
        col = mix(col, slime_col, slime_mask * 0.58);
        rough = mix(rough, 0.08, slime_mask);
        clearcoat = max(clearcoat, slime_mask * 0.85);
    }

    // Porous wetness physics: darken albedo 35-45% & drop roughness
    float wet_factor = smoothstep(0.45, 0.95, moisture);
    col *= mix(1.0, 0.60, wet_factor);
    rough = mix(rough, 0.14, wet_factor * 0.80);

    if (overlay_mode > 0) {
        vec3 ov = texture(overlay_field_tex, sim_uv).rgb;
        float val = overlay_mode == 1 ? ov.r : (overlay_mode == 2 ? ov.g : ov.b);
        vec3 heat = mix(vec3(0.08, 0.18, 0.55), vec3(0.95, 0.75, 0.12), clamp(val, 0.0, 1.0));
        col = mix(col, heat, 0.55);
    }

    ALBEDO = col;
    NORMAL_MAP = n_map;
    ROUGHNESS = rough;
    CLEARCOAT = clearcoat;
}
