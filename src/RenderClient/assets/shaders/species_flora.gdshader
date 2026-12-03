shader_type spatial;
render_mode cull_disabled, depth_draw_opaque, diffuse_burley, specular_schlick_ggx;

uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.28;
uniform float hex_apothem = 3.4641016;
uniform float wind_strength : hint_range(0.0, 0.08) = 0.016;

varying vec3 v_world_pos;
varying vec4 v_color;
varying vec2 v_uv;
varying vec4 v_custom; // (maturity, turgor, senescence, pigment_shift)
varying float v_local_y;

void vertex() {
    v_custom = INSTANCE_CUSTOM;
    v_color = COLOR;
    v_uv = UV;
    v_local_y = VERTEX.y;

    float turgor = clamp(v_custom.y, 0.0, 1.0);
    float tip = clamp(VERTEX.y * 1.4, 0.0, 1.0);
    float tip2 = tip * tip;

    // Turgor wilt droop & subtle root-pinned breeze sway
    VERTEX.y -= (1.0 - turgor) * 0.06 * tip2;
    float phase = MODEL_MATRIX[3].x * 2.1 + MODEL_MATRIX[3].z * 1.7;
    float sway = sin(TIME * 1.35 + phase + VERTEX.y * 2.5) * wind_strength * tip2;
    VERTEX.x += sway;
    VERTEX.z += sway * 0.65;

    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    float hex_d = max(abs(v_world_pos.z), 0.8660254037844386 * abs(v_world_pos.x) + 0.5 * abs(v_world_pos.z)) - hex_apothem;
    if (hex_d > 0.005) {
        discard;
    }

    if (!FRONT_FACING) {
        NORMAL = -NORMAL;
    }

    float turgor = clamp(v_custom.y, 0.0, 1.0);
    float senescence = clamp(v_custom.z, 0.0, 1.0);
    float pig = (v_custom.w - 0.5) * 0.16;

    // Convert authored sRGB vertex color to linear space
    vec3 col = pow(clamp(v_color.rgb, vec3(0.0), vec3(1.0)), vec3(2.2));
    col = clamp(col + vec3(pig * 0.4, pig * 0.7, -pig * 0.3), vec3(0.015), vec3(0.90));
    col = mix(col, col * vec3(1.18, 0.92, 0.55), senescence * 0.65);

    bool is_lamina = v_color.a < 0.25;
    float rough;
    float spec;
    vec3 backlight;

    if (is_lamina) {
        // Leaves, petals, fern pinnae, fronds
        float across = abs(v_uv.y - 0.5) * 2.0;
        float midrib = 1.0 - smoothstep(0.02, 0.14, abs(v_uv.y - 0.5));
        float rib_phase = v_uv.x * 6.5 + across * 0.55;
        float rib_sine = sin(rib_phase * 6.2831853);
        float lateral = exp(-rib_sine * rib_sine * 7.5) * smoothstep(0.18, 0.60, across) * (1.0 - smoothstep(0.85, 1.0, across));

        col *= 1.0 + midrib * 0.07 - lateral * 0.04;

        float relief_h = midrib * 0.025 + lateral * 0.006;
        vec3 n = normalize(NORMAL);
        vec3 dpx = dFdx(VERTEX);
        vec3 dpy = dFdy(VERTEX);
        vec3 rgrad = dFdx(relief_h) * cross(dpy, n) + dFdy(relief_h) * cross(n, dpx);
        float rarea = max(length(cross(dpx, dpy)), 0.0001);
        vec3 roff = rgrad * (0.035 / rarea);
        roff *= min(1.0, 0.14 / max(length(roff), 0.0001));
        NORMAL = normalize(n - roff);

        rough = mix(0.62, 0.34, ambient_wetness * 0.65);
        spec = 0.20;
        backlight = col * mix(0.28, 0.52, 1.0 - senescence);
    } else {
        // Stems, woody stalks, mosses, lichens, fungi
        rough = mix(0.80, 0.44, ambient_wetness * 0.60);
        spec = 0.14;
        backlight = col * 0.08;
    }

    // Wetness darkening & Specular AA
    col *= mix(1.0, 0.72, ambient_wetness * 0.45);
    vec3 ndx = dFdx(NORMAL);
    vec3 ndy = dFdy(NORMAL);
    float nvar = dot(ndx, ndx) + dot(ndy, ndy);
    rough = clamp(sqrt(rough * rough + min(2.0 * nvar, 0.20)), 0.28, 0.96);

    ALBEDO = col;
    ROUGHNESS = rough;
    SPECULAR = spec;
    BACKLIGHT = backlight;
    AO = mix(0.58, 1.0, smoothstep(0.0, 0.12, max(v_local_y, 0.0)));
    AO_LIGHT_AFFECT = 0.72;
}
