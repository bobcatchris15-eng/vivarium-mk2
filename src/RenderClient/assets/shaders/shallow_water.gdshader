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

    // Subtle organic creek micro-ripples
    float w1 = sin(v_world_pos.x * 95.0 + TIME * 1.8) * cos(v_world_pos.z * 82.0 - TIME * 1.4);
    float w2 = cos(v_world_pos.x * 140.0 - TIME * 2.1 + v_world_pos.z * 110.0);
    vec2 ripple_n = vec2(w1, w2) * 0.035;

    vec2 refracted_uv = clamp(SCREEN_UV + ripple_n * refraction_strength, vec2(0.001), vec2(0.999));
    vec3 refracted = texture(screen_tex, refracted_uv).rgb;

    float absorb = clamp(depth_cm / 4.5, 0.0, 1.0);
    vec3 water_col = mix(shallow_tint, deep_tint, absorb);
    vec3 final_col = mix(refracted, refracted * water_col, 0.35 + 0.45 * absorb);

    float fresnel = pow(1.0 - max(dot(NORMAL, VIEW), 0.0), 4.0);
    ALBEDO = final_col + vec3(0.15, 0.18, 0.18) * fresnel;
    ALPHA = smoothstep(0.04, 0.25, depth_cm) * (0.72 + 0.24 * absorb);
    ROUGHNESS = 0.04;
    SPECULAR = 0.9;
    NORMAL = normalize(vec3(ripple_n.x, 1.0, ripple_n.y));
}
