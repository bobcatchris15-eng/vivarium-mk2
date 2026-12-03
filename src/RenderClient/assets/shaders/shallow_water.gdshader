shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;

uniform sampler2D screen_tex : hint_screen_texture, filter_linear_mipmap;
uniform sampler2D water_depth_tex : filter_linear, repeat_disable;

uniform vec3 shallow_tint : source_color = vec3(0.42, 0.56, 0.48);
uniform vec3 deep_tint : source_color = vec3(0.12, 0.24, 0.19);
uniform float refraction_strength = 0.018;

varying vec3 v_world_pos;

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    vec2 sim_uv = clamp(v_world_pos.xz / 8.0 + 0.5, vec2(0.0), vec2(1.0));
    float depth_cm = texture(water_depth_tex, sim_uv).r * 10.0;

    if (depth_cm < 0.04) {
        discard;
    }

    // Smooth organic creek ripples (world-space delta transformed to view-space NORMAL)
    float w1 = sin(v_world_pos.x * 14.0 + TIME * 1.4) * cos(v_world_pos.z * 11.0 - TIME * 1.1);
    float w2 = cos(v_world_pos.x * 19.0 - TIME * 1.7 + v_world_pos.z * 16.0);
    vec2 ripple_n = vec2(w1, w2) * 0.022;

    vec2 refracted_uv = clamp(SCREEN_UV + ripple_n * refraction_strength, vec2(0.001), vec2(0.999));
    vec3 refracted = texture(screen_tex, refracted_uv).rgb;

    float absorb = clamp(depth_cm / 4.0, 0.0, 1.0);
    vec3 water_col = mix(shallow_tint, deep_tint, absorb);
    vec3 final_col = mix(refracted, water_col, 0.25 + 0.35 * absorb);

    NORMAL = normalize(NORMAL + (VIEW_MATRIX * vec4(ripple_n.x, 0.0, ripple_n.y, 0.0)).xyz);
    float fresnel = pow(1.0 - max(dot(NORMAL, VIEW), 0.0), 4.0);
    ALBEDO = final_col + vec3(0.18, 0.24, 0.24) * fresnel;
    ALPHA = smoothstep(0.04, 0.22, depth_cm) * (0.76 + 0.20 * absorb);
    ROUGHNESS = 0.03;
    SPECULAR = 0.85;
}
