shader_type spatial;
render_mode cull_disabled, depth_draw_opaque;

uniform sampler2D vat_pos_tex : filter_nearest, repeat_disable;
uniform sampler2D thickness_tex : filter_linear, repeat_disable;
uniform sampler2D species_lut_tex : filter_nearest, repeat_disable;

uniform vec3 bud_color : source_color = vec3(0.55, 0.24, 0.16);
uniform vec3 backlight_tint : source_color = vec3(0.45, 0.72, 0.18);
uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.25;
uniform float sway_strength : hint_range(0.0, 0.05) = 0.008;

varying vec4 v_physio;
varying vec4 v_inst_col;
varying vec2 v_uv1;

void vertex() {
    v_physio = INSTANCE_CUSTOM; // (maturity, turgor, chlorophyll, senescence)
    v_inst_col = COLOR;         // (species_lut_u, pigment_shift, aquatic_flag, 1.0)
    v_uv1 = UV;

    float maturity = clamp(v_physio.x, 0.0, 1.0);
    float turgor = clamp(v_physio.y, 0.0, 1.0);

    // Base-to-tip delayed phase eliminates balloon scaling
    float phase = clamp(maturity * 1.32 - UV2.y * 0.32, 0.0, 1.0);
    float stage_f = phase * 3.0;
    int s0 = clamp(int(floor(stage_f)), 0, 2);
    int s1 = s0 + 1;
    float frac = stage_f - float(s0);

    float u = UV2.x;
    vec3 p0 = textureLod(vat_pos_tex, vec2(u, (float(s0) + 0.5) / 4.0), 0.0).xyz;
    vec3 p1 = textureLod(vat_pos_tex, vec2(u, (float(s1) + 0.5) / 4.0), 0.0).xyz;
    vec3 morphed = mix(p0, p1, frac);

    float is_aquatic = step(0.5, v_inst_col.b);
    float droop = (1.0 - turgor) * 0.20 * UV2.y * UV2.y * (1.0 - is_aquatic);
    morphed.y -= droop;

    float instance_phase = MODEL_MATRIX[3].x * 13.7 + MODEL_MATRIX[3].z * 9.1;
    float sway_amp = mix(sway_strength, sway_strength * 3.2, is_aquatic);
    float sway_freq = mix(1.3, 2.2, is_aquatic);
    float sway = sin(TIME * sway_freq + instance_phase + UV2.y * 2.8) * sway_amp * UV2.y * (0.35 + 0.65 * maturity);
    morphed.x += sway;

    VERTEX = morphed;
}

void fragment() {
    float maturity = clamp(v_physio.x, 0.0, 1.0);
    float turgor = clamp(v_physio.y, 0.0, 1.0);
    float chlorophyll = clamp(v_physio.z, 0.0, 1.0);
    float senescence = clamp(v_physio.w, 0.0, 1.0);

    float lut_u = v_inst_col.r;
    vec4 row0 = textureLod(species_lut_tex, vec2(lut_u, 0.125), 0.0); // mature color.rgb + cab
    vec4 row1 = textureLod(species_lut_tex, vec2(lut_u, 0.375), 0.0); // secondary/senescent color.rgb + thickness_mm
    vec4 row2 = textureLod(species_lut_tex, vec2(lut_u, 0.625), 0.0); // roughness, clearcoat, trichome, variance

    vec3 mature_col = row0.rgb;
    vec3 senescent_col = row1.rgb;
    float cab_norm = clamp(row0.a, 0.1, 1.2);
    float opt_thick = clamp(row1.a * 2.5, 0.1, 1.0);
    float base_rough = row2.r;
    float clearcoat_val = row2.g;
    float trichome_val = row2.b;

    // Apply subtle per-individual genetic pigment shift
    float pig = (v_inst_col.g - 0.5) * 0.22;
    mature_col = clamp(mature_col + vec3(pig * 0.5, pig * 0.8, -pig * 0.3), vec3(0.02), vec3(0.95));

    vec3 thick_sample = texture(thickness_tex, v_uv1).rgb;
    float thickness = clamp(thick_sample.r * (0.6 + 0.5 * opt_thick), 0.1, 1.0);
    float vein_mask = thick_sample.g;

    vec3 col = mix(bud_color, mature_col, smoothstep(0.05, 0.45, maturity) * clamp(chlorophyll * cab_norm, 0.15, 1.1));
    col = mix(col, senescent_col, smoothstep(0.0, 0.9, senescence));
    col = mix(col, col * 0.72, vein_mask * 0.35);

    float wet = clamp(ambient_wetness + turgor * 0.35 + v_inst_col.b * 0.5, 0.0, 1.0);
    col *= mix(1.0, 0.64, wet * 0.60);

    float fresnel = pow(1.0 - abs(dot(NORMAL, VIEW)), 3.0);
    col += vec3(0.18, 0.22, 0.14) * fresnel * trichome_val;

    ALBEDO = col;
    ROUGHNESS = mix(base_rough, 0.14, clearcoat_val * (0.4 + 0.6 * wet) * (1.0 - senescence * 0.5));
    CLEARCOAT = clearcoat_val * (0.4 + 0.6 * wet);
    CLEARCOAT_ROUGHNESS = mix(0.24, 0.08, wet);

    float translucency = clamp(1.0 - thickness, 0.10, 0.85) * (1.0 - senescence * 0.7);
    BACKLIGHT = mix(backlight_tint, mature_col * 1.25, 0.45) * translucency * 0.65;
}
