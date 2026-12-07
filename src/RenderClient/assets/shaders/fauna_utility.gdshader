shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform int locomotion_mode = 0; // 0=crawl, 1=burrow, 2=swim, 3=benthic, 4=hop
uniform bool use_pbr_tex = false;
uniform bool lookdev_static = false;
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

    if (!lookdev_static) {
        float phase = INSTANCE_CUSTOM.r + TIME * (locomotion_mode == 2 ? 9.0 : (locomotion_mode == 4 ? 7.5 : 5.5));
        if (locomotion_mode == 2) {
            // Graceful posterior tail-flex undulation for swimming shrimp/scuds/mantis
            float tail_w = smoothstep(0.02, 0.28, VERTEX.z);
            VERTEX.y += sin(phase - VERTEX.z * 7.0) * 0.032 * tail_w;
            VERTEX.x += cos(phase * 0.5 + VERTEX.z * 5.0) * 0.015 * tail_w;
        } else if (locomotion_mode == 3) {
            // Subtle benthic glide & rear furca sway
            float rear_w = smoothstep(0.04, 0.30, VERTEX.z);
            VERTEX.x += sin(phase + VERTEX.z * 5.0) * 0.018 * rear_w;
        } else if (locomotion_mode == 4) {
            // Rhythmic landhopper bounce + antenna flick
            float hop_arc = max(0.0, sin(phase * 0.65));
            VERTEX.y += hop_arc * hop_arc * 0.055;
        } else {
            // Rigid carapace core; subtle scuttle roll & appendage tremor weighted away from core
            float dist_core = smoothstep(0.08, 0.24, abs(VERTEX.x) + max(0.0, -VERTEX.z - 0.14));
            VERTEX.y += sin(phase + VERTEX.x * 14.0) * 0.012 * dist_core;
            VERTEX.x += sin(phase * 0.5) * 0.006;
        }
    }
}

void fragment() {
    if (use_pbr_tex) {
        vec4 alb = texture(albedo_tex, UV);
        vec4 orm = texture(orm_tex, UV);
        // Linear mesh COLOR_0: r=crease AO, g=material tag, b=speckle mask, a=per-plate ID
        float crease_ao = clamp(v_color.r, 0.20, 1.0);
        float mat_tag = v_color.g;
        float speck_mask = clamp(v_color.b, 0.0, 1.0);
        float part_id = v_color.a;

        if (mat_tag < 0.12) {
            // Glossy obsidian compound eye cornea
            ALBEDO = vec3(0.022, 0.018, 0.020);
            ROUGHNESS = 0.06;
            SPECULAR = 0.85;
            CLEARCOAT = 0.95;
            CLEARCOAT_ROUGHNESS = 0.05;
            AO = 1.0;
        } else {
            float tone = 0.90 + 0.20 * fract(v_inst_seed * 13.7 + part_id * 0.37);
            float spk = smoothstep(0.68, 0.92, hash31(floor(v_local_pos * 48.0 + vec3(v_inst_seed * 11.3))));
            vec3 col = alb.rgb * tone;
            col = mix(col, col * vec3(0.70, 0.66, 0.58), spk * speck_mask * 0.32);

            if (mat_tag < 0.38) {
                // Iridescent / translucent accent (shrimp fans, mantis armor, fiddler claw, amber frill)
                float fres = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 2.5);
                col = mix(col, col * vec3(1.22, 1.14, 1.06) + vec3(0.04, 0.06, 0.05), fres * 0.45);
                BACKLIGHT = col * (0.42 * (1.0 - orm.a));
                ROUGHNESS = clamp(orm.g * 0.82, 0.12, 0.72);
                CLEARCOAT = locomotion_mode == 2 ? 0.58 : 0.34;
                CLEARCOAT_ROUGHNESS = 0.16;
            } else if (mat_tag > 0.88) {
                // Matte calcareous shell / mineral crest
                ROUGHNESS = clamp(orm.g + 0.18, 0.45, 0.94);
                CLEARCOAT = 0.04;
                CLEARCOAT_ROUGHNESS = 0.40;
            } else {
                // Primary calcified carapace / tergite plates & articulated limbs
                ROUGHNESS = clamp(orm.g + (0.5 - part_id) * 0.08, 0.16, 0.88);
                CLEARCOAT = locomotion_mode == 2 ? 0.48 : 0.22;
                CLEARCOAT_ROUGHNESS = 0.22;
            }

            ALBEDO = clamp(col, vec3(0.03), vec3(0.92));
            NORMAL_MAP = texture(normal_tex, UV).rgb;
            NORMAL_MAP_DEPTH = 1.15;
            METALLIC = orm.b;
            AO = clamp(orm.r * crease_ao, 0.18, 1.0);
            AO_LIGHT_AFFECT = 0.75;
        }
    } else {
        ALBEDO = COLOR.rgb;
        ROUGHNESS = locomotion_mode == 2 ? 0.16 : 0.32;
        CLEARCOAT = 0.35;
        CLEARCOAT_ROUGHNESS = 0.18;
    }
}
