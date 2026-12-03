shader_type spatial;
render_mode cull_disabled, depth_draw_opaque, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_alpha_tex : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D orm_thickness_tex : filter_linear_mipmap_anisotropic, repeat_disable;

uniform bool has_secondary_tex = false;
uniform sampler2D secondary_albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D secondary_normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D secondary_orm_tex : filter_linear_mipmap_anisotropic, repeat_disable;

uniform vec3 stem_color : source_color = vec3(0.24, 0.20, 0.14);
uniform vec3 backlight_tint : source_color = vec3(0.45, 0.65, 0.18);
uniform float backlight_strength : hint_range(0.0, 1.5) = 0.55;
uniform float cuticle_clearcoat : hint_range(0.0, 1.0) = 0.22;
uniform float roughness_scale : hint_range(0.2, 1.6) = 1.0;
uniform bool is_aquatic = false;
uniform bool is_slime = false;
uniform bool is_tileable = false;
uniform bool use_alpha_scissor = true;

uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.28;
uniform float hex_apothem = 3.4641016;
uniform float wind_strength : hint_range(0.0, 0.08) = 0.014;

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
        float phase = MODEL_MATRIX[3].x * 2.3 + MODEL_MATRIX[3].z * 1.9;
        float freq = is_aquatic ? 2.1 : 1.35;
        float amp = wind_strength * (is_aquatic ? 2.4 : 1.0);
        float sway = sin(TIME * freq + phase + VERTEX.y * 3.0) * amp * tip2;
        VERTEX.x += sway;
        VERTEX.z += sway * 0.65;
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
        // Glossy pulsing amber protoplasmic slime or secondary plum flower
        float pulse = is_slime ? (0.80 + 0.20 * sin(TIME * 2.4 + v_world_pos.x * 28.0 + v_world_pos.z * 24.0)) : 1.0;
        vec3 col = is_slime ? vec3(0.48, 0.24, 0.03) * pulse : vec3(0.24, 0.10, 0.14);
        ALBEDO = col;
        ROUGHNESS = is_slime ? 0.14 : 0.62;
        SPECULAR = is_slime ? 0.65 : 0.22;
        CLEARCOAT = is_slime ? 0.85 : 0.10;
        EMISSION = is_slime ? col * 0.12 : vec3(0.0);
        AO = 0.85;
    } else if (part_tag > 0.5 && part_tag < 1.5) {
        // Woody stem, copper stolon, rhizome, or hanging water-root
        vec3 col = clamp(stem_color + vec3(pig * 0.3, pig * 0.4, -pig * 0.2), vec3(0.02), vec3(0.85));
        col *= mix(1.0, 0.70, ambient_wetness * 0.50);
        ALBEDO = col;
        ROUGHNESS = mix(0.76, 0.38, ambient_wetness * 0.55);
        SPECULAR = 0.18;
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

        float rough = clamp(orm.g * roughness_scale, 0.18, 0.94);
        rough = mix(rough, max(0.16, rough * 0.62), ambient_wetness * 0.55);

        ALBEDO = col;
        NORMAL_MAP = n_map;
        NORMAL_MAP_DEPTH = 1.15;
        ROUGHNESS = rough;
        SPECULAR = 0.14;
        CLEARCOAT = mix(cuticle_clearcoat * 0.22, cuticle_clearcoat * 0.60, ambient_wetness);
        CLEARCOAT_ROUGHNESS = mix(0.46, 0.26, ambient_wetness);

        float thick = orm.b;
        BACKLIGHT = mix(col, backlight_tint, 0.30) * (1.0 - thick * 0.55) * backlight_strength * (1.0 - senescence * 0.5);
        AO = clamp(orm.r * mix(0.62, 1.0, smoothstep(0.0, 0.25, v_uv2.y)), 0.28, 1.0);
        AO_LIGHT_AFFECT = 0.70;
    }
}
