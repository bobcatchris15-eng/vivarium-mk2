shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, depth_test_disabled;

uniform vec4 ring_color : source_color = vec4(0.36, 0.78, 0.59, 0.92);
uniform float radius_m = 0.35;
uniform float is_selection = 0.0;
uniform float pulse_time = 0.0;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;

void fragment() {
    // PlaneMesh is 2.4 x 2.4 so UV in [0,1] maps [-1.2, +1.2] in local space
    vec2 p = (UV - 0.5) * 2.4;
    float r = length(p);
    float ang = atan(p.y, p.x);

    // Scale-compensated stroke width so hairlines stay crisp from 0.15m to 1.80m
    float px_world = max(fwidth(r), 0.004);
    float stroke = clamp(0.014 / max(radius_m, 0.15), 0.012, 0.055);
    stroke = max(stroke, px_world * 1.4);

    float alpha = 0.0;

    if (is_selection > 0.5) {
        // Gentle breathing pulse on the outer brackets
        float pulse = 1.0 + 0.025 * sin(pulse_time * 2.4);
        float target_r = 1.0 * pulse;

        // Subtle inner solid hairline ring
        float inner_ring = 1.0 - smoothstep(stroke * 0.45, stroke * 0.45 + px_world, abs(r - 0.88));
        alpha += inner_ring * 0.32;

        // Rotating 4-arc botanical selection brackets
        float rot_ang = ang - pulse_time * 0.45;
        float arc_wave = cos(rot_ang * 4.0);
        float arc_mask = smoothstep(-0.15, 0.15, arc_wave);
        float bracket = 1.0 - smoothstep(stroke * 0.9, stroke * 0.9 + px_world, abs(r - target_r));
        alpha += bracket * arc_mask * 0.95;

        // Soft outer halo
        float halo = exp(-pow((r - target_r) / 0.10, 2.0)) * 0.20;
        alpha += halo * arc_mask;

        // Faint radial ground wash
        float wash = (1.0 - smoothstep(0.0, 0.88, r)) * 0.10;
        alpha += wash;
    } else {
        // Tool cursor: crisp main hairline ring
        float main_ring = 1.0 - smoothstep(stroke * 0.75, stroke * 0.75 + px_world, abs(r - 1.0));
        alpha += main_ring * 0.92;

        // 4 subtle cardinal ticks on the outside
        float tick_mask = smoothstep(0.94, 0.985, abs(cos(ang * 2.0)));
        float tick_band = step(0.98, r) * (1.0 - smoothstep(1.08, 1.11, r));
        alpha += tick_mask * tick_band * 0.70;

        // Subtle inner gradient wash (stronger near the rim)
        float inner_fill = smoothstep(0.25, 1.0, r) * (1.0 - smoothstep(0.98, 1.01, r));
        alpha += inner_fill * 0.14;

        // Precision center dot for small-radius tools
        float dot_r = clamp(0.045 / max(radius_m, 0.15), 0.025, 0.09);
        float center_dot = 1.0 - smoothstep(dot_r, dot_r + px_world, r);
        alpha += center_dot * 0.55;
    }

    if (alpha <= 0.004) discard;

    // Depth-aware occlusion (Godot Forward+ Reverse-Z: closer fragments have larger z)
    float scene_depth = texture(depth_tex, SCREEN_UV).r;
    float vis = (FRAGCOORD.z < scene_depth - 0.00025) ? 0.24 : 1.0;

    ALBEDO = ring_color.rgb;
    ALPHA = clamp(alpha * ring_color.a * vis, 0.0, 1.0);
}
