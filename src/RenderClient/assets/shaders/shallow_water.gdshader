shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;

uniform sampler2D screen_tex : hint_screen_texture, filter_linear_mipmap;
uniform sampler2D water_depth_tex : filter_linear, repeat_disable;

uniform vec3 shallow_tint : source_color = vec3(0.15, 0.27, 0.21);
uniform vec3 deep_tint : source_color = vec3(0.045, 0.135, 0.105);
uniform float refraction_strength = 0.026;
uniform float hex_apothem = 3.4641016;

varying vec3 v_world_pos;
varying vec3 v_world_normal;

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

// Analytic C-infinity smooth high-frequency capillary ripple gradient
vec2 eval_ripple_grad(vec2 xz, float t) {
    vec2 g = vec2(0.0);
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
    v_world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
    // Strict hex clip allowing the exact hex rim & aquarium-wall cross-section to render cleanly
    float hex_d = -1.0;
    if (hex_apothem < 100.0) {
        hex_d = max(abs(v_world_pos.z), 0.8660254037844386 * abs(v_world_pos.x) + 0.5 * abs(v_world_pos.z)) - hex_apothem;
        if (hex_d > 0.02) {
            discard;
        }
    }

    bool is_cut_wall = abs(v_world_normal.y) < 0.35;
    vec2 sample_xz = v_world_pos.xz;
    if (is_cut_wall) {
        sample_xz -= normalize(v_world_normal.xz + vec2(1e-5)) * 0.12;
    } else if (hex_apothem < 100.0 && hex_d > -0.14) {
        sample_xz -= normalize(v_world_pos.xz + vec2(1e-5)) * (hex_d + 0.14);
    }

    vec2 sim_uv = clamp(sample_xz / 8.0 + 0.5, vec2(0.0), vec2(1.0));
    vec4 wdata = texture(water_depth_tex, sim_uv);
    float depth_cm = wdata.r * 10.0;
    vec2 flow_vel = wdata.gb;
    float turb = wdata.a;

    if (is_cut_wall) {
        // Clean transparent aquarium-wall cross-section looking straight into the submerged bed
        vec3 refracted = texture(screen_tex, clamp(SCREEN_UV, vec2(0.001), vec2(0.999))).rgb;
        float d_eff = max(0.0, depth_cm);
        vec3 tint_filter = mix(vec3(1.0), vec3(0.62, 0.74, 0.60), smoothstep(0.04, 0.40, depth_cm));
        vec3 transmit = tint_filter * exp(-d_eff * vec3(0.44, 0.22, 0.30));
        float meniscus_line = smoothstep(0.90, 0.995, UV.y);

        vec3 n_view = normalize((VIEW_MATRIX * vec4(v_world_normal, 0.0)).xyz);
        NORMAL = n_view;
        float ndotv = clamp(dot(n_view, VIEW), 0.0, 1.0);
        float fresnel = pow(1.0 - ndotv, 4.2);

        ALBEDO = mix(shallow_tint * 0.24, vec3(0.32, 0.48, 0.43), meniscus_line * 0.22);
        EMISSION = refracted * transmit + vec3(0.04, 0.08, 0.07) * meniscus_line;
        ALPHA = smoothstep(0.0, 0.04, depth_cm);
        ROUGHNESS = 0.03;
        SPECULAR = mix(0.18, 0.45, fresnel);
    } else {
        if (depth_cm < 0.05) {
            discard;
        }

        // Dual-phase flow-map advection so ripples & refraction travel downstream
        float speed = length(flow_vel);
        vec2 advect_dir = flow_vel * 0.14;
        float phase0 = fract(TIME * 0.45);
        float phase1 = fract(phase0 + 0.5);
        float p_blend = abs(phase0 * 2.0 - 1.0);

        float ripple_scale = smoothstep(0.05, 0.55, depth_cm);
        float flow_boost = 1.0 + smoothstep(0.12, 2.2, speed) * 2.1 + turb * 1.3;
        vec2 g0 = eval_ripple_grad(v_world_pos.xz - advect_dir * phase0, TIME);
        vec2 g1 = eval_ripple_grad(v_world_pos.xz - advect_dir * phase1, TIME);
        vec2 rgrad = mix(g0, g1, p_blend) * ripple_scale * flow_boost;

        if (speed > 0.15) {
            vec2 fdir = flow_vel / speed;
            vec2 ortho = vec2(-fdir.y, fdir.x);
            float flow_amp = smoothstep(0.15, 2.0, speed) * ripple_scale;

            // Cross-current capillary wavelets traveling smoothly downstream
            float cross_wave = sin(dot(v_world_pos.xz, fdir) * 26.0 - TIME * speed * 4.5 + sin(dot(v_world_pos.xz, ortho) * 14.0) * 1.4);
            rgrad += fdir * (cross_wave * 0.0024 * flow_amp);

            // Longitudinal flow ribbons
            float streak_coord = dot(v_world_pos.xz, ortho) * 42.0 + dot(v_world_pos.xz, fdir) * 8.0 - TIME * speed * 2.2;
            float streak = cos(streak_coord) * 0.0022 * flow_amp;
            rgrad += ortho * streak;
        }

        // Combine analytic ripples with sloped stream surface normal
        vec3 base_n = normalize(v_world_normal);
        vec3 world_n = normalize(vec3(base_n.x - rgrad.x, base_n.y, base_n.z - rgrad.y));
        NORMAL = normalize((VIEW_MATRIX * vec4(world_n, 0.0)).xyz);

        float eff_refract = refraction_strength * (1.0 + smoothstep(0.15, 2.2, speed) * 0.65);
        vec2 refracted_uv = clamp(SCREEN_UV + rgrad * eff_refract, vec2(0.001), vec2(0.999));
        vec3 refracted = texture(screen_tex, refracted_uv).rgb;

        float d_eff = max(0.0, depth_cm - 0.06);
        vec3 tint_filter = mix(vec3(1.0), vec3(0.54, 0.68, 0.54), smoothstep(0.04, 0.40, depth_cm));
        vec3 transmit = tint_filter * exp(-d_eff * vec3(0.54, 0.28, 0.38));
        float absorb = clamp(d_eff / 3.8, 0.0, 1.0);

        float meniscus = 1.0 - smoothstep(0.05, 0.36, depth_cm);
        vec3 refracted_darkened = refracted * transmit * mix(1.0, 0.62, meniscus * 0.50);

        float ndotv = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
        float fresnel = pow(1.0 - ndotv, 4.6);
        float grazing_damp = smoothstep(0.04, 0.42, ndotv);
        float rim_damp = smoothstep(0.02, -0.55, hex_d);
        float spec_mask = grazing_damp * mix(0.18, 1.0, rim_damp);

        // Minimal aeration whisper only on sharpest turbulent crests (~90% less whiteness)
        float slope_foam = smoothstep(0.05, 0.28, 1.0 - base_n.y);
        float vel_foam = smoothstep(0.6, 3.2, speed);
        float foam_raw = clamp(turb * 0.70 + slope_foam * 0.55 + vel_foam * 0.20, 0.0, 1.0);
        float foam_n = mix(
            vnoise(v_world_pos.xz * 24.0 - advect_dir * phase0 * 6.0),
            vnoise(v_world_pos.xz * 24.0 - advect_dir * phase1 * 6.0),
            p_blend);
        float foam = smoothstep(0.68, 0.96, foam_raw * (0.45 + 0.65 * foam_n)) * 0.09;

        vec3 scatter_col = mix(shallow_tint, deep_tint, absorb);
        vec3 water_albedo = scatter_col * (0.20 + 0.42 * absorb) * mix(0.55, 1.0, grazing_damp);
        ALBEDO = mix(water_albedo, vec3(0.55, 0.64, 0.60), foam);
        EMISSION = refracted_darkened * (1.0 - 0.28 * absorb) + scatter_col * 0.035 * absorb;
        ALPHA = clamp(smoothstep(0.05, 0.22, depth_cm) + foam * 0.15, 0.0, 1.0);
        ROUGHNESS = clamp(0.048 + 0.026 * (1.0 - ripple_scale) + foam * 0.25, 0.044, 0.35);
        SPECULAR = mix(0.09, 0.28, fresnel) * spec_mask * (1.0 - foam * 0.4);
    }
}
