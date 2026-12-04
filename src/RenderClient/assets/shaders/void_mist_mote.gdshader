shader_type spatial;
render_mode blend_mix, depth_draw_never, unshaded, cull_disabled;

varying vec4 v_custom;

void vertex() {
    v_custom = INSTANCE_CUSTOM;
    // Camera-facing billboard preserving instance scale
    vec3 scale = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
        INV_VIEW_MATRIX[0] * scale.x,
        INV_VIEW_MATRIX[1] * scale.y,
        INV_VIEW_MATRIX[2] * scale.z,
        MODEL_MATRIX[3]);
}

void fragment() {
    vec2 centered = (UV - vec2(0.5)) * 2.0;
    float r2 = dot(centered, centered);
    if (r2 > 1.0) {
        discard;
    }
    // Ultra-soft Gaussian radial mist/spore falloff (never hard bokeh polka-dots)
    float edge = 1.0 - r2;
    float soft = exp(-r2 * 5.2) * edge * edge;
    // Warm sunlit pollen above canopy (v_custom.r > 0.5) vs cool void mist below rim
    vec3 pollen_col = vec3(0.88, 0.82, 0.62);
    vec3 mist_col = vec3(0.48, 0.58, 0.68);
    ALBEDO = mix(mist_col, pollen_col, clamp(v_custom.r, 0.0, 1.0));
    ALPHA = soft * clamp(v_custom.g, 0.012, 0.055);
}
