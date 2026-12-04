shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;

uniform sampler2D screen_tex : hint_screen_texture, filter_linear_mipmap;
uniform sampler2D water_depth_tex : filter_linear, repeat_disable;

uniform vec3 shallow_tint : source_color = vec3(0.06, 0.14, 0.10);
uniform vec3 deep_tint : source_color = vec3(0.015, 0.055, 0.042);
uniform float refraction_strength = 0.020;
uniform float hex_apothem = 3.4641016;

varying vec3 v_world_pos;

// Analytic C-infinity smooth high-frequency capillary ripple gradient (delicate sparkling water ripples, zero broad cotton-ball specular lenses!)
vec2 eval_ripple_grad(vec2 xz, float t) {
    vec2 g = vec2(0.0);
    // Subtle slow breeze tilt + multi-directional fine capillary ripples (wavelengths 4..26 cm)
    vec2 k1 = vec2(14.5, 9.2);
    g += k1 * cos(dot(k1, xz) + t * 1.55) * 0.00085;
    vec2 k2 = vec2(-18.4, 21.6);
    g += k2 * cos(dot(k2, xz) - t * 1.85) * 0.00080;
    vec2 k3 = vec2(34.2, -26.8);
    g += k3 * cos(dot(k3, xz) + t * 2.35) * 0.00072;
    vec2 k4 = vec2(-52.7, -38.5);
    g += k4 * cos(dot(k4, xz) - t * 2.90) * 0.00058;
    vec2 k5 = vec2(84.4, 62.1);
    g += k5 * cos(dot(k5, xz) + t * 3.55) * 0.00042;
    vec2 k6 = vec2(-118.5, 79.3);
    g += k6 * cos(dot(k6, xz) - t * 4.20) * 0.00030;
    vec2 k7 = vec2(46.0, -134.0);
    g += k7 * cos(dot(k7, xz) + t * 4.85) * 0.00024;
    return g;
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    // Strict hex clip so zero stair-stepped water quads overhang into the void
    float hex_d = -1.0;
    if (hex_apothem < 100.0) {
        hex_d = max(abs(v_world_pos.z), 0.8660254037844386 * abs(v_world_pos.x) + 0.5 * abs(v_world_pos.z)) - hex_apothem;
        if (hex_d > -0.02) {
            discard;
        }
    }

    vec2 sim_uv = clamp(v_world_pos.xz / 8.0 + 0.5, vec2(0.0), vec2(1.0));
    float depth_cm = texture(water_depth_tex, sim_uv).r * 10.0;

    if (depth_cm < 0.24) {
        discard;
    }

    // Analytic world-space ripple normal (completely independent of mesh triangle boundaries!)
    float ripple_scale = smoothstep(0.20, 0.80, depth_cm);
    vec2 rgrad = eval_ripple_grad(v_world_pos.xz, TIME) * ripple_scale;
    vec3 world_n = normalize(vec3(-rgrad.x, 1.0, -rgrad.y));
    NORMAL = normalize((VIEW_MATRIX * vec4(world_n, 0.0)).xyz);

    vec2 refracted_uv = clamp(SCREEN_UV + rgrad * refraction_strength, vec2(0.001), vec2(0.999));
    vec3 refracted = texture(screen_tex, refracted_uv).rgb;

    // Physical Beer-Lambert optical absorption (no double-lighting: refracted transmission goes into EMISSION!)
    float d_eff = max(0.0, depth_cm - 0.16);
    vec3 transmit = exp(-d_eff * vec3(0.46, 0.22, 0.28));
    float absorb = clamp(d_eff / 3.8, 0.0, 1.0);

    // Subtle darkened wet meniscus band right at shallow shoreline edge
    float meniscus = 1.0 - smoothstep(0.24, 0.58, depth_cm);
    vec3 refracted_darkened = refracted * transmit * mix(1.0, 0.62, meniscus * 0.50);

    float ndotv = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
    float fresnel = pow(1.0 - ndotv, 4.6);
    // Dampen grazing-angle sky IBL glare & far void-rim reflection so far water never reads as a frosted grey shelf!
    float grazing_damp = smoothstep(0.04, 0.42, ndotv);
    float rim_damp = smoothstep(-0.02, -0.55, hex_d);
    float spec_mask = grazing_damp * mix(0.18, 1.0, rim_damp);

    // Deep dark emerald-tea scatter in ALBEDO; crisp transmitted riverbed in EMISSION
    vec3 scatter_col = mix(shallow_tint, deep_tint, absorb);
    ALBEDO = scatter_col * (0.06 + 0.22 * absorb) * mix(0.42, 1.0, grazing_damp);
    EMISSION = refracted_darkened * (1.0 - 0.34 * absorb);
    ALPHA = smoothstep(0.24, 0.62, depth_cm);
    // Crisp capillary roughness + restrained HDR specular so highlights read as fine liquid sparkles without white bloom pills
    ROUGHNESS = clamp(0.048 + 0.026 * (1.0 - ripple_scale), 0.044, 0.078);
    SPECULAR = mix(0.09, 0.28, fresnel) * spec_mask;
}
