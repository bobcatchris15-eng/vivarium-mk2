shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D bark_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D bark_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D bark_roughness : filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D moss_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D moss_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;

uniform vec3 bark_tint : source_color = vec3(0.36, 0.28, 0.21);
uniform float hex_apothem = 3.4641016;
uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.28;
uniform float moss_amount : hint_range(0.0, 1.0) = 0.55;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying vec4 v_color;
varying vec2 v_uv;
varying vec2 v_uv2;

float hash21(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 34.23);
    return fract(p.x * p.y);
}

float vnoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    float a = hash21(i);
    float b = hash21(i + vec2(1.0, 0.0));
    float c = hash21(i + vec2(0.0, 1.0));
    float d = hash21(i + vec2(1.0, 1.0));
    return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

float fbm(vec2 p) {
    float v = 0.0;
    float a = 0.5;
    for (int i = 0; i < 4; i++) {
        v += a * vnoise(p);
        p = p * 2.03 + vec2(17.1, 31.7);
        a *= 0.5;
    }
    return v;
}

vec3 bump_from_height(vec3 n, vec3 view_pos, float height) {
    vec3 dx = dFdx(view_pos);
    vec3 dy = dFdy(view_pos);
    vec3 rx = cross(dy, n);
    vec3 ry = cross(n, dx);
    float det = dot(dx, rx);
    vec3 grad = (rx * dFdx(height) + ry * dFdy(height)) * sign(det) / max(abs(det), 1e-7);
    return normalize(n - grad);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_color = COLOR;
    v_uv = UV;
    v_uv2 = UV2;
}

void fragment() {
    if (!FRONT_FACING) {
        NORMAL = -NORMAL;
    }
    vec3 wn = normalize(v_world_normal * (FRONT_FACING ? 1.0 : -1.0));

    float alpha_tag = v_color.a;
    bool is_cut_plane = (alpha_tag > 0.90 && alpha_tag < 0.98);
    bool is_amber_resin = (alpha_tag < 0.22);
    bool is_fungi_or_cone = (alpha_tag >= 0.22 && alpha_tag < 0.50);
    bool is_root = (alpha_tag >= 0.50 && alpha_tag < 0.88);

    float hex_d = max(abs(v_world_pos.z), 0.8660254037844386 * abs(v_world_pos.x) + 0.5 * abs(v_world_pos.z)) - hex_apothem;
    if (is_root && hex_d > 0.003) {
        discard;
    }

    if (is_amber_resin) {
        // Recessed amber-resin pith seams (glass_pith_lantern_banyan): glassy amber specular + subtle warm internal depth
        float flow = fbm(vec2(v_world_pos.x * 6.0 + v_world_pos.z * 6.0, v_world_pos.y * 3.5));
        float bubbles = smoothstep(0.72, 0.88, vnoise(v_world_pos.xy * 26.0 + v_world_pos.z * 18.0));
        float ndotv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
        float fresnel = pow(1.0 - ndotv, 3.0);
        vec3 deep_amber = vec3(0.38, 0.14, 0.02);
        vec3 honey_amber = vec3(0.86, 0.44, 0.07);
        vec3 col = mix(deep_amber, honey_amber, 0.38 + 0.55 * flow);
        col = mix(col, vec3(0.98, 0.72, 0.28), bubbles * 0.35 + fresnel * 0.25);
        ALBEDO = col;
        ROUGHNESS = clamp(0.12 + 0.10 * (1.0 - flow), 0.08, 0.26);
        SPECULAR = 0.82;
        CLEARCOAT = 0.92;
        CLEARCOAT_ROUGHNESS = 0.08;
        EMISSION = mix(deep_amber, honey_amber, flow) * (0.14 + 0.16 * ndotv);
        AO = 0.75 + 0.25 * flow;
    } else if (is_cut_plane) {
        // Cutaway cross-section plane: UV.x = radial distance from pith, UV.y = height
        float radius = max(v_uv.x, 0.0);
        float broad = fbm(vec2(radius * 3.0 + 1.7, v_uv.y * 0.45 + 8.2));
        float ring_warp = (vnoise(vec2(v_uv.y * 0.85 + 1.9, radius * 2.2)) - 0.5) * 0.22;
        float wood_noise = fbm(vec2(radius * 6.5 + 2.3, v_uv.y * 0.70 + 5.1));
        float ring_phase = fract(radius * 12.0 + ring_warp + (wood_noise - 0.5) * 0.18);
        float ring_line = 1.0 - smoothstep(0.05, 0.22, abs(ring_phase - 0.5));

        float fibre_warp = (fbm(vec2(v_uv.y * 0.55 + 4.0, radius * 4.5)) - 0.5) * 0.12;
        float fibres = fbm(vec2(radius * 26.0 + fibre_warp, v_uv.y * 1.1));
        float fine_fibre = vnoise(vec2(radius * 55.0 + fibre_warp * 1.6, v_uv.y * 2.2));
        float pith = 1.0 - smoothstep(0.02, 0.11, radius);
        float rays = smoothstep(0.72, 0.92, vnoise(vec2(radius * 6.5 + v_uv.y * 0.25, v_uv.y * 0.75 + 9.0)));

        vec3 heartwood = clamp(bark_tint * vec3(1.05, 0.85, 0.66), vec3(0.14, 0.09, 0.06), vec3(0.58, 0.44, 0.32));
        vec3 sapwood = clamp(bark_tint * vec3(1.75, 1.52, 1.22), vec3(0.32, 0.25, 0.18), vec3(0.84, 0.74, 0.58));
        float sap_edge = 0.44 + (broad - 0.5) * 0.24;
        float sap = smoothstep(sap_edge - 0.10, sap_edge + 0.10, radius);
        vec3 wood_col = mix(heartwood, sapwood, sap);

        wood_col *= 0.92 + (fibres - 0.5) * 0.16 + (fine_fibre - 0.5) * 0.06 + (broad - 0.5) * 0.16;
        wood_col *= 1.0 - ring_line * (0.18 + wood_noise * 0.06);
        wood_col *= 1.0 - rays * 0.08;
        wood_col = mix(wood_col, wood_col * vec3(0.52, 0.40, 0.28), pith * 0.55);

        ALBEDO = wood_col;
        ROUGHNESS = clamp(0.84 + (fibres - 0.5) * 0.08 + ring_line * 0.05, 0.76, 0.95);
        SPECULAR = 0.11;
        AO = 0.90 - ring_line * 0.08;
        float h = ring_line * 0.0018 + fine_fibre * 0.0006 - rays * 0.0009;
        NORMAL = bump_from_height(normalize(NORMAL), VERTEX, h);
    } else if (is_fungi_or_cone) {
        float mottle = fbm(v_world_pos.xz * 14.0 + vec2(v_world_pos.y * 2.5, -v_world_pos.y));
        float pores = smoothstep(0.70, 0.88, vnoise(v_world_pos.xz * 65.0 + v_world_pos.y * 12.0));
        ALBEDO = v_color.rgb * (0.86 + mottle * 0.26) * (1.0 - pores * 0.12);
        ROUGHNESS = clamp(0.82 + pores * 0.08, 0.76, 0.94);
        SPECULAR = 0.12;
        AO = 0.82 + 0.18 * mottle;
    } else {
        // Trunk, boughs & surface roots
        vec3 avg_sample = textureLod(bark_albedo, vec2(0.5), 9.0).rgb;
        float avg_lum = max(dot(avg_sample, vec3(0.2126, 0.7152, 0.0722)), 0.08);

        vec3 scan_col;
        vec3 scan_nrm;
        float scan_rgh;
        if (is_root) {
            vec3 blend = pow(abs(wn), vec3(4.0));
            blend /= max(dot(blend, vec3(1.0)), 0.001);
            float sc = 1.6;
            vec2 uv_x = v_world_pos.zy * sc;
            vec2 uv_y = v_world_pos.xz * sc;
            vec2 uv_z = v_world_pos.xy * sc;
            scan_col = texture(bark_albedo, uv_x).rgb * blend.x
                     + texture(bark_albedo, uv_y).rgb * blend.y
                     + texture(bark_albedo, uv_z).rgb * blend.z;
            scan_nrm = texture(bark_normal, uv_x).rgb * blend.x
                     + texture(bark_normal, uv_y).rgb * blend.y
                     + texture(bark_normal, uv_z).rgb * blend.z;
            scan_rgh = texture(bark_roughness, uv_x).r * blend.x
                     + texture(bark_roughness, uv_y).r * blend.y
                     + texture(bark_roughness, uv_z).r * blend.z;
        } else {
            vec2 buv = v_uv * vec2(0.85, 0.85);
            scan_col = texture(bark_albedo, buv).rgb;
            scan_nrm = texture(bark_normal, buv).rgb;
            scan_rgh = texture(bark_roughness, buv).r;
        }

        vec3 scan_rel = mix(scan_col, clamp(scan_col / avg_lum, vec3(0.58), vec3(1.38)), 0.42);
        float macro_fissure = fbm(vec2(v_uv.x * 3.2, v_uv.y * 0.75));
        // Subtle knot-eye grain rings & rainwater drip streaks
        float drip_streak = smoothstep(0.58, 0.84, fbm(vec2(v_uv.x * 6.5, v_uv.y * 0.35 + 4.1)));
        float knot_eye = smoothstep(0.74, 0.90, vnoise(vec2(v_uv.x * 2.4 + 3.1, v_uv.y * 1.1 + 1.7)));
        vec3 col = bark_tint * scan_rel * v_color.rgb * (0.86 + 0.28 * macro_fissure);
        col *= 1.0 - drip_streak * (0.14 + 0.14 * ambient_wetness);
        col = mix(col, col * vec3(0.76, 0.68, 0.58), knot_eye * 0.36);

        // Pale crustose lichen patches on weathered upper-mid bark
        float lichen_n = fbm(v_world_pos.xz * 4.2 + vec2(v_world_pos.y * 1.6, 5.3));
        float lichen_cov = smoothstep(0.66, 0.82, lichen_n) * smoothstep(0.35, 1.4, v_world_pos.y) * (is_root ? 0.25 : 0.65);
        col = mix(col, vec3(0.54, 0.60, 0.49), lichen_cov * 0.42);

        float bark_lum = dot(scan_rel, vec3(0.2126, 0.7152, 0.0722));
        float fissure_ao = smoothstep(0.32, 0.98, bark_lum * (0.85 + 0.3 * macro_fissure));
        float ao = mix(0.30, 1.0, fissure_ao);

        // Upward-facing velvet moss & mossy root-collar blending
        float up_mask = smoothstep(0.42, 0.82, wn.y);
        float root_collar_moss = (1.0 - smoothstep(0.0, 0.65, clamp(v_uv2.y, 0.0, 1.0))) * 0.55;
        float moss_noise = fbm(v_world_pos.xz * 2.8 + vec2(v_world_pos.y * 0.9, 1.7));
        float height_fade = is_root ? 1.0 : (1.0 - smoothstep(1.2, 4.8, v_world_pos.y) * 0.55);
        float moss_cov = clamp((up_mask + root_collar_moss) * smoothstep(0.34, 0.72, moss_noise + moss_amount * 0.35) * moss_amount * height_fade, 0.0, 0.88);
        vec3 moss_col = texture(moss_albedo, v_world_pos.xz * 1.4).rgb * vec3(0.72, 0.92, 0.56);
        vec3 moss_n = texture(moss_normal, v_world_pos.xz * 1.4).rgb;

        col = mix(col, moss_col, moss_cov);
        vec3 n_map = mix(scan_nrm, moss_n, moss_cov * 0.75);
        float rough = mix(clamp(scan_rgh * 0.95, 0.58, 0.94), 0.84, max(moss_cov, lichen_cov * 0.6));

        // Ground-contact dampness & soil embedding via UV2.y (0 at terrain -> 1 at >= 0.45m)
        float ground_t = clamp(v_uv2.y, 0.0, 1.0);
        float damp = (1.0 - smoothstep(0.0, 0.85, ground_t)) * (0.75 + 0.25 * vnoise(v_world_pos.xz * 5.0));
        col *= mix(1.0, 0.54, damp * 0.75);
        rough = mix(rough, clamp(rough * 0.58, 0.32, 0.72), damp * 0.70);
        ao = min(ao, mix(0.42, 1.0, smoothstep(0.0, 0.75, ground_t)));

        // Branch crotch & under-bough self-shadowing
        float under_bough = smoothstep(0.20, -0.60, wn.y) * smoothstep(0.7, 2.5, v_world_pos.y);
        ao *= mix(1.0, 0.52, under_bough);
        col *= mix(1.0, 0.76, under_bough * 0.55);

        // Ambient mist wetness
        col *= mix(1.0, 0.66, ambient_wetness * 0.55);
        rough = mix(rough, clamp(rough * 0.55, 0.24, 0.70), ambient_wetness * 0.60);

        // Specular AA
        vec3 ndx = dFdx(NORMAL);
        vec3 ndy = dFdy(NORMAL);
        float nvar = dot(ndx, ndx) + dot(ndy, ndy);
        rough = clamp(sqrt(rough * rough + min(2.0 * nvar, 0.22)), 0.28, 0.98);

        ALBEDO = col;
        NORMAL_MAP = n_map;
        NORMAL_MAP_DEPTH = is_root ? 1.35 : 1.65;
        ROUGHNESS = rough;
        SPECULAR = mix(0.18, 0.28, damp + ambient_wetness * 0.35);
        AO = clamp(ao, 0.16, 1.0);
        AO_LIGHT_AFFECT = 0.70;
    }
}
