shader_type sky;

uniform float daylight : hint_range(0.0, 1.0) = 1.0;
uniform vec3 sun_dir = vec3(0.45, 0.72, -0.52);

float hash31(vec3 p) {
    p = fract(p * vec3(443.8975, 397.2973, 491.1871));
    p += dot(p, p.yzx + 19.19);
    return fract((p.x + p.y) * p.z);
}

float vnoise3(vec3 p) {
    vec3 i = floor(p);
    vec3 f = fract(p);
    vec3 u = f * f * (3.0 - 2.0 * f);
    float n000 = hash31(i);
    float n100 = hash31(i + vec3(1.0, 0.0, 0.0));
    float n010 = hash31(i + vec3(0.0, 1.0, 0.0));
    float n110 = hash31(i + vec3(1.0, 1.0, 0.0));
    float n001 = hash31(i + vec3(0.0, 0.0, 1.0));
    float n101 = hash31(i + vec3(1.0, 0.0, 1.0));
    float n011 = hash31(i + vec3(0.0, 1.0, 1.0));
    float n111 = hash31(i + vec3(1.0, 1.0, 1.0));
    return mix(
        mix(mix(n000, n100, u.x), mix(n010, n110, u.x), u.y),
        mix(mix(n001, n101, u.x), mix(n011, n111, u.x), u.y),
        u.z);
}

float fbm3(vec3 p) {
    float v = 0.0;
    float a = 0.5;
    for (int i = 0; i < 3; i++) {
        v += a * vnoise3(p);
        p = p * 2.05 + vec3(7.1, 13.3, 5.7);
        a *= 0.5;
    }
    return v;
}

void sky() {
    vec3 dir = normalize(EYEDIR);
    vec3 sun = normalize(sun_dir);
    float up_t = clamp(dir.y * 0.5 + 0.5, 0.0, 1.0);
    float sun_align = max(dot(dir, sun), 0.0);

    if (AT_CUBEMAP_PASS) {
        // Restrained moody skylight dome so glossy water, wet foliage & dew never reflect milky bright grey skies!
        vec3 sky_hemi = mix(vec3(0.11, 0.14, 0.18), vec3(0.20, 0.26, 0.33), smoothstep(0.42, 0.95, up_t));
        vec3 ground_hemi = mix(vec3(0.06, 0.06, 0.06), vec3(0.10, 0.11, 0.12), smoothstep(0.0, 0.50, up_t));
        vec3 base_ibl = mix(ground_hemi, sky_hemi, smoothstep(0.35, 0.65, up_t));
        vec3 sun_lobe = vec3(0.72, 0.64, 0.52) * pow(sun_align, 8.0) * 0.42;
        vec3 night_ibl = vec3(0.03, 0.04, 0.07);
        COLOR = mix(night_ibl, base_ibl + sun_lobe, clamp(daylight, 0.0, 1.0));
    } else {
        // Deep abyssal enigmatic void — dark indigo-charcoal expanse, subtle wispy drift, zero horizon line
        vec3 nadir_col = vec3(0.004, 0.006, 0.010);
        vec3 mid_col = vec3(0.017, 0.024, 0.034);
        vec3 zenith_col = vec3(0.006, 0.010, 0.017);

        vec3 void_col = mix(nadir_col, mid_col, smoothstep(0.02, 0.52, up_t));
        void_col = mix(void_col, zenith_col, smoothstep(0.50, 0.98, up_t));

        // Subtle wispy multi-octave void drift (purely atmospheric, zero clouds/stars/horizon)
        float wisp1 = fbm3(dir * 2.4 + vec3(0.0, TIME * 0.004, 0.0));
        float wisp2 = fbm3(dir * 5.2 + vec3(wisp1 * 1.4, -TIME * 0.003, wisp1 * 0.9));
        float drift = (wisp1 * 0.6 + wisp2 * 0.4 - 0.5) * 0.011;
        void_col += vec3(drift * 0.72, drift * 0.90, drift * 1.15);

        // Barely perceptible warm directional air-glow toward the unseen sun
        void_col += vec3(0.016, 0.014, 0.012) * pow(sun_align, 3.0);

        vec3 night_void = vec3(0.003, 0.005, 0.009) + vec3(0.004, 0.006, 0.010) * smoothstep(0.2, 0.9, up_t);
        COLOR = max(mix(night_void, void_col, clamp(daylight, 0.0, 1.0)), vec3(0.0));
    }
}
