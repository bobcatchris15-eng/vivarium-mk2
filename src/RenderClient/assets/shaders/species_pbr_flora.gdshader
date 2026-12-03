shader_type spatial;
render_mode cull_disabled, depth_draw_opaque, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_alpha_tex : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D orm_thickness_tex : filter_linear_mipmap_anisotropic, repeat_disable;

uniform bool has_secondary_tex = false;
uniform sampler2D secondary_albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D secondary_normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D secondary_orm_tex : filter_linear_mipmap_anisotropic, repeat_disable;

uniform bool has_stem_pbr = false;
uniform sampler2D stem_albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D stem_normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D stem_roughness_tex : filter_linear_mipmap_anisotropic, repeat_enable;

uniform bool has_organ_pbr = false;
uniform sampler2D organ_normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D organ_roughness_tex : filter_linear_mipmap_anisotropic, repeat_enable;

uniform vec3 stem_color : source_color = vec3(0.24, 0.20, 0.14);
uniform vec3 secondary_color : source_color = vec3(0.55, 0.32, 0.14);
uniform float secondary_roughness : hint_range(0.05, 1.0) = 0.35;
uniform vec3 backlight_tint : source_color = vec3(0.45, 0.65, 0.18);
uniform float backlight_strength : hint_range(0.0, 1.5) = 0.55;
uniform float cuticle_clearcoat : hint_range(0.0, 1.0) = 0.22;
uniform float specular_strength : hint_range(0.0, 0.6) = 0.14;
uniform float roughness_scale : hint_range(0.2, 1.6) = 1.0;
uniform bool is_aquatic = false;
uniform bool is_slime = false;
uniform bool is_tileable = false;
uniform bool use_alpha_scissor = true;

uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.28;
uniform float hex_apothem = 3.4641016;
uniform float wind_strength : hint_range(0.0, 0.08) = 0.0;

varying vec3 v_world_pos;
varying vec2 v_uv;
varying vec2 v_uv2;
varying vec4 v_custom; // (maturity, turgor, senescence, pigment_shift)

void vertex() {
    v_uv = UV;
    v_uv2 = UV2;
    v_custom = INSTANCE_CUSTOM;

    float turgor = clamp(v_custom.y, 0.0, 1.0);
    float tip_t = clamp(v_uv2.y, 0.0, 1.0);
    float tip2 = tip_t * tip_t;

    if (!is_slime) {
        VERTEX.y -= (1.0 - turgor) * 0.045 * tip2;
    }

    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    if (hex_apothem < 100.0) {
        float hex_d = max(abs(v_world_pos.z), 0.8660254037844386 * abs(v_world_pos.x) + 0.5 * abs(v_world_pos.z)) - hex_apothem;
        if (hex_d > 0.005) {
            discard;
        }
    }

    if (!FRONT_FACING) {
        NORMAL = -NORMAL;
    }

    float part_tag = v_uv2.x;
    float senescence = clamp(v_custom.z, 0.0, 1.0);
    float pig = (v_custom.w - 0.5) * 0.12;
    vec2 uv_sample = is_tileable ? fract(v_uv) : clamp(v_uv, vec2(0.001), vec2(0.999));

    if (is_slime || (part_tag > 1.5 && !has_secondary_tex)) {
        // Glossy pulsing amber protoplasmic slime or species-specific secondary organ with PBR normal/roughness
        float pulse = is_slime ? (0.80 + 0.20 * sin(TIME * 2.4 + v_world_pos.x * 28.0 + v_world_pos.z * 24.0)) : 1.0;
        vec2 org_uv = v_uv * 2.5;
        float mottle = sin(v_uv.x * 31.4 + v_world_pos.x * 42.0) * cos(v_uv.y * 25.1 + v_world_pos.z * 38.0) * 0.12;
        vec3 col = is_slime ? vec3(0.48, 0.24, 0.03) * pulse : clamp(secondary_color * (1.0 + mottle), vec3(0.02), vec3(0.90));
        float org_rgh = secondary_roughness;
        if (has_organ_pbr && !is_slime) {
            NORMAL_MAP = texture(organ_normal_tex, org_uv).rgb;
            NORMAL_MAP_DEPTH = 1.15;
            float r_tex = texture(organ_roughness_tex, org_uv).r;
            org_rgh = clamp(mix(secondary_roughness, r_tex, 0.45), 0.10, 0.96);
            col *= mix(0.84, 1.16, r_tex);
        }
        ALBEDO = col;
        ROUGHNESS = is_slime ? 0.14 : org_rgh;
        SPECULAR = is_slime ? 0.65 : mix(0.32, 0.05, org_rgh);
        CLEARCOAT = is_slime ? 0.85 : (org_rgh < 0.24 ? 0.35 : 0.0);
        EMISSION = is_slime ? col * 0.12 : vec3(0.0);
        BACKLIGHT = is_slime ? vec3(0.0) : col * 0.22;
        AO = clamp(0.75 + mottle, 0.45, 1.0);
    } else if (part_tag > 0.5 && part_tag < 1.5) {
        // Woody stem, copper stolon, rhizome, or hanging water-root with PBR bark detail
        vec2 stem_uv = v_uv * vec2(2.0, 4.0);
        vec3 col = clamp(stem_color + vec3(pig * 0.3, pig * 0.4, -pig * 0.2), vec3(0.02), vec3(0.85));
        float rgh = mix(0.84, 0.48, ambient_wetness * 0.45);
        if (has_stem_pbr) {
            vec3 b_alb = texture(stem_albedo_tex, stem_uv).rgb;
            col = clamp(col * mix(vec3(1.0), b_alb * 1.9, 0.68), vec3(0.02), vec3(0.88));
            NORMAL_MAP = texture(stem_normal_tex, stem_uv).rgb;
            NORMAL_MAP_DEPTH = 1.25;
            rgh = clamp(mix(rgh, texture(stem_roughness_tex, stem_uv).r, 0.55), 0.28, 0.96);
        }
        col *= mix(1.0, 0.70, ambient_wetness * 0.50);
        ALBEDO = col;
        ROUGHNESS = rgh;
        SPECULAR = 0.08;
        AO = mix(0.55, 1.0, smoothstep(0.0, 0.25, v_uv2.y));
    } else {
        bool use_sec = (part_tag > 1.5 && has_secondary_tex);
        vec4 alb_a = use_sec ? texture(secondary_albedo_tex, uv_sample) : texture(albedo_alpha_tex, uv_sample);
        if (use_alpha_scissor && alb_a.a < 0.45) {
            discard;
        }

        vec3 n_map = use_sec ? texture(secondary_normal_tex, uv_sample).rgb : texture(normal_tex, uv_sample).rgb;
        vec4 orm = use_sec ? texture(secondary_orm_tex, uv_sample) : texture(orm_thickness_tex, uv_sample);

        vec3 col = alb_a.rgb;
        col = clamp(col + vec3(pig * 0.25, pig * 0.45, -pig * 0.15), vec3(0.015), vec3(0.92));
        // Abaxial (underside) subtly paler & warmer
        if (!FRONT_FACING) {
            col = mix(col, col * vec3(1.10, 1.12, 0.96), 0.38);
        }
        col = mix(col, col * vec3(1.15, 0.90, 0.52), senescence * 0.55);
        col *= mix(1.0, 0.76, ambient_wetness * 0.40);

        float rough = clamp(orm.g * roughness_scale, 0.18, 0.96);
        if (cuticle_clearcoat >= 0.06) {
            rough = mix(rough, max(0.18, rough * 0.68), ambient_wetness * 0.45);
        }

        ALBEDO = col;
        NORMAL_MAP = n_map;
        NORMAL_MAP_DEPTH = 1.25;
        ROUGHNESS = rough;
        SPECULAR = specular_strength * (1.0 - rough * 0.70);
        CLEARCOAT = cuticle_clearcoat < 0.06 ? 0.0 : mix(cuticle_clearcoat * 0.18, cuticle_clearcoat * 0.52, ambient_wetness);
        CLEARCOAT_ROUGHNESS = mix(0.46, 0.26, ambient_wetness);

        float thick = orm.a;
        BACKLIGHT = mix(col, backlight_tint, 0.30) * (1.0 - thick * 0.55) * backlight_strength * (1.0 - senescence * 0.5);
        AO = clamp(orm.r * mix(0.62, 1.0, smoothstep(0.0, 0.25, v_uv2.y)), 0.28, 1.0);
        AO_LIGHT_AFFECT = 0.70;
    }
}
