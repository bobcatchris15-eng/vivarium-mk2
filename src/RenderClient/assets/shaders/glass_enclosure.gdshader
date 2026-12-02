shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;

uniform vec3 glass_tint : source_color = vec3(0.75, 0.88, 0.85);
uniform float mist_condensation : hint_range(0.0, 1.0) = 0.04;

void fragment() {
    float fresnel = pow(1.0 - abs(dot(NORMAL, VIEW)), 5.0);
    ALBEDO = glass_tint;
    ALPHA = clamp(0.003 + fresnel * 0.18 + mist_condensation * 0.05, 0.002, 0.24);
}
