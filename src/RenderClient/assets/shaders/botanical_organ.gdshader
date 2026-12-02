shader_type spatial;
render_mode cull_disabled, depth_draw_opaque;

uniform sampler2D vat_pos_tex : filter_nearest, repeat_disable;
uniform sampler2D thickness_tex : filter_linear, repeat_disable;

uniform vec3 bud_color : source_color = vec3(0.55, 0.24, 0.16);
uniform vec3 mature_color : source_color = vec3(0.16, 0.34, 0.13);
uniform vec3 senescent_color : source_color = vec3(0.42, 0.31, 0.14);
uniform vec3 backlight_tint : source_color = vec3(0.45, 0.72, 0.18);

uniform float cuticle_clearcoat : hint_range(0.0, 1.0) = 0.65;
uniform float trichome_velvet : hint_range(0.0, 1.0) = 0.25;
uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.25;
uniform float sway_strength : hint_range(0.0, 0.05) = 0.008;

varying vec4 v_physio;
varying vec2 v_uv1;

void vertex() {
    v_physio = INSTANCE_CUSTOM; // (maturity, turgor, chlorophyll, senescence)
    v_uv1 = UV;

    float maturity = clamp(v_physio.x, 0.0, 1.0);
    float turgor = clamp(v_physio.y, 0.0, 1.0);

    // Base-to-tip delayed phase eliminates balloon scaling
    float phase = clamp(maturity * 1.32 - UV2.y * 0.32, 0.0, 1.0);
    float stage_f = phase * 3.0; // 4 stages: 0, 1, 2, 3
    int s0 = clamp(int(floor(stage_f)), 0, 2);
    int s1 = s0 + 1;
    float frac = stage_f - float(s0);

    float u = UV2.x;
    float v0 = (float(s0) + 0.5) / 4.0;
    float v1 = (float(s1) + 0.5) / 4.0;

    vec3 p0 = textureLod(vat_pos_tex, vec2(u, v0), 0.0).xyz;
    vec3 p1 = textureLod(vat_pos_tex, vec2(u, v1), 0.0).xyz;
    vec3 morphed = mix(p0, p1, frac);

    // Subtle turgor droop when VPD rises / hydration drops
    float droop = (1.0 - turgor) * 0.22 * UV2.y * UV2.y;
    morphed.y -= droop;

    // Gentle asynchronous mist-draft sway
    float instance_phase = NODE_POSITION_WORLD.x * 13.7 + NODE_POSITION_WORLD.z * 9.1;
    float sway = sin(TIME * 1.3 + instance_phase + UV2.y * 2.5) * sway_strength * UV2.y * (0.4 + 0.6 * maturity);
    morphed.x += sway;

    VERTEX = morphed;
}

void fragment() {
    float maturity = clamp(v_physio.x, 0.0, 1.0);
    float turgor = clamp(v_physio.y, 0.0, 1.0);
    float chlorophyll = clamp(v_physio.z, 0.0, 1.0);
    float senescence = clamp(v_physio.w, 0.0, 1.0);

    vec3 thick_sample = texture(thickness_tex, v_uv1).rgb;
    float thickness = thick_sample.r;
    float vein_mask = thick_sample.g;

    // Physiological color ramp: anthocyanin bud -> deep chlorophyll -> mottled ochre senescence
    vec3 col = mix(bud_color, mature_color, smoothstep(0.05, 0.48, maturity) * chlorophyll);
    col = mix(col, senescent_color, smoothstep(0.0, 0.9, senescence));

    // Subtle vein darkening on surface
    col = mix(col, col * 0.72, vein_mask * 0.35);

    // Porous wetness physics: darken diffuse albedo & sharpen clearcoat
    float wet = clamp(ambient_wetness + turgor * 0.35, 0.0, 1.0);
    col *= mix(1.0, 0.62, wet * 0.65);

    // Velvet trichome rim sheen on fuzzy bryophytes/hairs
    float fresnel = pow(1.0 - abs(dot(NORMAL, VIEW)), 3.0);
    col += vec3(0.18, 0.22, 0.14) * fresnel * trichome_velvet;

    ALBEDO = col;
    ROUGHNESS = mix(0.68, 0.16, cuticle_clearcoat * (0.5 + 0.5 * wet) * (1.0 - senescence * 0.6));
    CLEARCOAT = cuticle_clearcoat * (0.4 + 0.6 * wet);
    CLEARCOAT_ROUGHNESS = mix(0.24, 0.08, wet);

    // Warm backlit mesophyll translucency silhouetted by thickness & veins
    float translucency = clamp(1.0 - thickness, 0.12, 0.92) * (1.0 - senescence * 0.7);
    BACKLIGHT = backlight_tint * translucency * 1.15;
}
