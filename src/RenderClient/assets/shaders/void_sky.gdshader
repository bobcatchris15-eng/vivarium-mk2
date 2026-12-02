shader_type sky;

uniform float daylight : hint_range(0.0, 1.0) = 1.0;
uniform vec3 sun_dir = vec3(0.45, 0.72, -0.52);

void sky() {
    vec3 dir = normalize(EYEDIR);
    vec3 sun = normalize(sun_dir);
    float up_t = clamp(dir.y * 0.5 + 0.5, 0.0, 1.0);
    float sun_align = max(dot(dir, sun), 0.0);

    if (AT_CUBEMAP_PASS) {
        // Balanced soft PBR ambient irradiance & specular reflection dome
        vec3 sky_hemi = mix(vec3(0.32, 0.36, 0.40), vec3(0.54, 0.64, 0.76), smoothstep(0.45, 0.95, up_t));
        vec3 ground_hemi = mix(vec3(0.24, 0.22, 0.19), vec3(0.34, 0.34, 0.33), smoothstep(0.0, 0.50, up_t));
        vec3 base_ibl = mix(ground_hemi, sky_hemi, smoothstep(0.35, 0.65, up_t));
        vec3 sun_lobe = vec3(1.15, 1.04, 0.88) * pow(sun_align, 6.0) * 0.75;
        vec3 night_ibl = vec3(0.08, 0.10, 0.14);
        COLOR = mix(night_ibl, base_ibl + sun_lobe, clamp(daylight, 0.0, 1.0));
    } else {
        // Vague, undefined atmospheric void — zero horizon line, zero clouds, zero scene
        vec3 nadir_col = vec3(0.028, 0.033, 0.040);
        vec3 mid_col = vec3(0.088, 0.100, 0.112);
        vec3 zenith_col = vec3(0.048, 0.058, 0.070);

        vec3 void_col = mix(nadir_col, mid_col, smoothstep(0.05, 0.52, up_t));
        void_col = mix(void_col, zenith_col, smoothstep(0.50, 0.96, up_t));

        // Ultra-subtle low-frequency abstract mist drift
        float drift = sin(dir.x * 2.7 + dir.z * 1.9) * cos(dir.y * 3.1 - dir.x * 1.3) * 0.009;
        void_col += vec3(drift * 0.85, drift * 0.95, drift * 1.05);

        // Barely perceptible broad warm air-glow toward the sun
        void_col += vec3(0.045, 0.042, 0.036) * pow(sun_align, 2.5);

        vec3 night_void = vec3(0.014, 0.017, 0.026) + vec3(0.008, 0.011, 0.018) * smoothstep(0.2, 0.9, up_t);
        COLOR = max(mix(night_void, void_col, clamp(daylight, 0.0, 1.0)), vec3(0.0));
    }
}
