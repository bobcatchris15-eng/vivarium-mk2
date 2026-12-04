shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform int locomotion_mode = 0; // 0=crawl, 1=burrow, 2=swim, 3=fly
uniform bool use_pbr_tex = false;
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic;
uniform sampler2D orm_tex : filter_linear_mipmap_anisotropic;

varying vec4 v_color;
varying vec3 v_local_pos;
varying float v_inst_seed;

float hash31(vec3 p) {
    p = fract(p * vec3(443.8975, 397.2973, 491.1871));
    p += dot(p, p.yzx + 19.19);
    return fract((p.x + p.y) * p.z);
}

void vertex() {
    v_color = COLOR;
    v_local_pos = VERTEX;
    v_inst_seed = INSTANCE_CUSTOM.g;

    float phase = INSTANCE_CUSTOM.r + TIME * (locomotion_mode == 3 ? 28.0 : (locomotion_mode == 2 ? 9.0 : 5.5));
    if (locomotion_mode == 2) {
        // Sinusoidal aquatic swim undulation along body Z
        VERTEX.x += sin(phase + VERTEX.z * 6.0) * 0.06 * abs(VERTEX.z);
    } else if (locomotion_mode == 3) {
        // High-frequency wing flutter on lateral vertices
        float wing = smoothstep(0.15, 0.45, abs(VERTEX.x));
        VERTEX.y += sin(phase) * 0.24 * wing;
    } else {
        // Subtle peristaltic crawl/gait pulse
        VERTEX.y += sin(phase + VERTEX.z * 5.0) * 0.022;
    }
}

void fragment() {
    if (use_pbr_tex) {
        vec4 alb = texture(albedo_tex, UV);
        vec4 orm = texture(orm_tex, UV);
        // Linear mesh COLOR_0: r=joint/coxal crease AO, g=part tag, b=speckle mask, a=sub-part ID
        float crease_ao = clamp(v_color.r, 0.25, 1.0);
        float speck_mask = clamp(v_color.b, 0.0, 1.0);
        float part_id = v_color.a;

        // Per-instance subtle carapace/chitin tint & freckling variation
        float tone = 0.88 + 0.24 * fract(v_inst_seed * 13.7 + part_id * 0.37);
        float spk = smoothstep(0.68, 0.92, hash31(floor(v_local_pos * 48.0 + vec3(v_inst_seed * 11.3))));
        vec3 col = alb.rgb * tone;
        col = mix(col, col * vec3(0.72, 0.68, 0.58), spk * speck_mask * 0.35);

        ALBEDO = clamp(col, vec3(0.03), vec3(0.92));
        NORMAL_MAP = texture(normal_tex, UV).rgb;
        NORMAL_MAP_DEPTH = 1.15;
        ROUGHNESS = clamp(orm.g + (0.5 - part_id) * 0.08, 0.14, 0.92);
        AO = clamp(orm.r * crease_ao, 0.20, 1.0);
        AO_LIGHT_AFFECT = 0.75;
        CLEARCOAT = locomotion_mode == 3 ? 0.15 : (locomotion_mode == 2 ? 0.52 : 0.32);
        CLEARCOAT_ROUGHNESS = 0.20;
    } else {
        ALBEDO = COLOR.rgb;
        ROUGHNESS = locomotion_mode == 2 ? 0.12 : 0.26;
        CLEARCOAT = locomotion_mode == 3 ? 0.15 : 0.62;
        CLEARCOAT_ROUGHNESS = 0.14;
    }
}
