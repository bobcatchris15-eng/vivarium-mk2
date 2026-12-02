shader_type spatial;
render_mode cull_disabled, depth_draw_opaque, diffuse_burley, specular_schlick_ggx;

uniform vec3 foliage_color : source_color = vec3(0.18, 0.34, 0.16);
uniform vec3 bark_color : source_color = vec3(0.32, 0.24, 0.18);
uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.28;
uniform float wind_strength : hint_range(0.0, 0.15) = 0.032;

varying vec4 v_custom; // (crown_ao, sunlit_exposure, hue_shift, wind_phase)
varying vec2 v_uv1;
varying float v_is_twig;
varying float v_tip_t;

void vertex() {
    v_custom = INSTANCE_CUSTOM;
    v_uv1 = UV;
    v_is_twig = UV2.x;
    v_tip_t = clamp(UV2.y, 0.0, 1.0);

    // Tip-only gentle organic breeze sway (v_tip_t == 0 at branch junction => zero detachment)
    float phase = v_custom.w + MODEL_MATRIX[3].x * 1.9 + MODEL_MATRIX[3].z * 2.3;
    float gust = sin(TIME * 1.45 + phase) * 0.65 + sin(TIME * 2.7 + phase * 1.4) * 0.35;
    float sway = gust * wind_strength * (v_tip_t * v_tip_t);
    VERTEX.x += sway;
    VERTEX.y += sway * 0.45;
}

void fragment() {
    if (!FRONT_FACING) {
        NORMAL = -NORMAL;
    }

    float crown_ao = clamp(v_custom.x, 0.18, 1.0);
    float sunlit = clamp(v_custom.y, 0.0, 1.0);
    float hue_shift = (v_custom.z - 0.5) * 0.18;

    if (v_is_twig > 0.75) {
        // Internal woody sub-twig
        ALBEDO = bark_color * mix(0.65, 1.05, crown_ao) * mix(1.0, 0.68, ambient_wetness * 0.5);
        ROUGHNESS = mix(0.86, 0.48, ambient_wetness * 0.5);
        SPECULAR = 0.14;
        BACKLIGHT = vec3(0.0);
        AO = mix(0.45, 0.90, crown_ao);
        AO_LIGHT_AFFECT = 0.68;
    } else if (v_is_twig > 0.25) {
        // Small spruce cone scale
        ALBEDO = vec3(0.32, 0.22, 0.12) * mix(0.75, 1.05, crown_ao);
        ROUGHNESS = 0.82;
        SPECULAR = 0.16;
        BACKLIGHT = vec3(0.0);
        AO = 0.75;
    } else {
        // 3D curved leaf / needle lamina
        float across = abs(v_uv1.x - 0.5) * 2.0;
        float midrib = 1.0 - smoothstep(0.02, 0.14, abs(v_uv1.x - 0.5));
        float rib_phase = v_uv1.y * 6.5 + across * 0.55;
        float rib_sine = sin(rib_phase * 6.2831853);
        float lateral = exp(-rib_sine * rib_sine * 7.5) * smoothstep(0.18, 0.60, across) * (1.0 - smoothstep(0.85, 1.0, across));

        vec3 base_col = clamp(
            foliage_color + vec3(hue_shift * 0.45, hue_shift * 0.75, -hue_shift * 0.25),
            vec3(0.03),
            vec3(0.88)
        );
        // Deepen interior shadowed leaves, warm sunlit outer tips
        vec3 col = base_col * mix(0.58, 1.08, crown_ao);
        col = mix(col, col * vec3(1.18, 1.24, 0.86), sunlit * v_tip_t * 0.48);
        col *= 1.0 + midrib * 0.08 - lateral * 0.05;
        col *= mix(1.0, 0.68, ambient_wetness * 0.45);

        // Subtle midrib & lateral vein normal relief
        float relief_h = (midrib * 0.035 + lateral * 0.008);
        vec3 n = normalize(NORMAL);
        vec3 dpx = dFdx(VERTEX);
        vec3 dpy = dFdy(VERTEX);
        vec3 rgrad = dFdx(relief_h) * cross(dpy, n) + dFdy(relief_h) * cross(n, dpx);
        float rarea = max(length(cross(dpx, dpy)), 0.0001);
        vec3 roff = rgrad * (0.045 / rarea);
        roff *= min(1.0, 0.15 / max(length(roff), 0.0001));
        NORMAL = normalize(n - roff);

        float rough = mix(0.66, 0.38, ambient_wetness * 0.65);
        vec3 ndx = dFdx(NORMAL);
        vec3 ndy = dFdy(NORMAL);
        float nvar = dot(ndx, ndx) + dot(ndy, ndy);
        rough = clamp(sqrt(rough * rough + min(2.0 * nvar, 0.20)), 0.36, 0.92);

        ALBEDO = col;
        ROUGHNESS = rough;
        SPECULAR = 0.16;
        CLEARCOAT = mix(0.05, 0.24, ambient_wetness);
        CLEARCOAT_ROUGHNESS = 0.34;

        float translucency = (1.0 - midrib * 0.5) * mix(0.24, 0.78, sunlit) * (0.55 + 0.45 * v_tip_t);
        BACKLIGHT = mix(col * 1.35, vec3(0.42, 0.58, 0.12), 0.35) * translucency;
        AO = clamp(crown_ao * mix(0.68, 1.0, v_tip_t), 0.24, 1.0);
        AO_LIGHT_AFFECT = 0.68;
    }
}
