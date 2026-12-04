shader_type spatial;
render_mode cull_disabled, depth_draw_opaque, diffuse_burley, specular_schlick_ggx;

uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.28;
uniform float hex_apothem = 3.4641016;
uniform float wind_strength : hint_range(0.0, 0.08) = 0.016;

uniform sampler2D terrain_height_tex : filter_linear, repeat_disable;
uniform bool enable_terrain_conform = false;
uniform int ground_conform_mode = 1;
uniform float basal_conform_height = 0.24;
uniform float root_anchor_radius = 0.09;
uniform float ground_clearance = 0.012;
uniform float support_cushion = 0.055;

varying vec3 v_world_pos;
varying vec4 v_color;
varying vec2 v_uv;
varying vec4 v_custom; // (signed maturity, turgor, senescence, pigment_shift)
varying float v_local_y;

float sample_terrain_y(vec2 xz) {
    vec2 uv = clamp(xz / 8.0 + 0.5, vec2(0.0078125), vec2(0.9921875));
    return texture(terrain_height_tex, uv).r;
}

void vertex() {
    v_custom = INSTANCE_CUSTOM;
    v_color = COLOR;
    v_uv = UV;
    v_local_y = VERTEX.y;

    float turgor = clamp(v_custom.y, 0.0, 1.0);
    float tip = clamp(VERTEX.y * 1.4, 0.0, 1.0);
    float tip2 = tip * tip;

    // Turgor wilt droop (swaying disabled)
    vec3 local_v = VERTEX;
    local_v.y -= (1.0 - turgor) * 0.06 * tip2;

    vec3 world_pos = (MODEL_MATRIX * vec4(local_v, 1.0)).xyz;
    vec3 world_nrm = normalize(MODEL_NORMAL_MATRIX * NORMAL);

    if (enable_terrain_conform) {
        float h_local = sample_terrain_y(world_pos.xz);
        float eps = 0.125;
        float dh_dx = (sample_terrain_y(world_pos.xz + vec2(eps, 0.0)) - sample_terrain_y(world_pos.xz - vec2(eps, 0.0))) / (2.0 * eps);
        float dh_dz = (sample_terrain_y(world_pos.xz + vec2(0.0, eps)) - sample_terrain_y(world_pos.xz - vec2(0.0, eps))) / (2.0 * eps);
        vec3 terrain_nrm = normalize(vec3(-dh_dx, 1.0, -dh_dz));

        bool is_ground_rooted = (v_custom.x >= 0.0) && (ground_conform_mode != 2);
        if (is_ground_rooted) {
            vec3 inst_origin = MODEL_MATRIX[3].xyz;
            float h_root = sample_terrain_y(inst_origin.xz);
            float delta_h = h_local - h_root;
            float local_h = max(VERTEX.y, 0.0);
            float radial_d = length(world_pos.xz - inst_origin.xz);
            float is_leaf_or_organ = COLOR.a < 0.25 ? 1.0 : 0.0;

            float base_w = exp(-local_h / max(0.08, basal_conform_height));
            world_pos.y += delta_h * base_w;
            world_nrm = normalize(vec3(world_nrm.x - world_nrm.y * dh_dx * base_w, world_nrm.y, world_nrm.z - world_nrm.y * dh_dz * base_w));

            float away_from_root = clamp(smoothstep(0.025, 0.085, local_h) + smoothstep(root_anchor_radius * 0.85, root_anchor_radius + 0.08, radial_d), 0.0, 1.0);
            float support_mask = max(is_leaf_or_organ, away_from_root);
            float clear = mix(0.008, ground_clearance, is_leaf_or_organ);
            float floor_y = h_local + clear;
            float k = support_cushion;
            float h_s = max(k - abs(world_pos.y - floor_y), 0.0) / k;
            float supported_y = max(world_pos.y, floor_y) + h_s * h_s * k * 0.25;
            float lift = (supported_y - world_pos.y) * support_mask;
            world_pos.y += lift;
            float support_blend = clamp(lift / max(0.02, k), 0.0, 1.0) * 0.55;
            world_nrm = normalize(mix(world_nrm, terrain_nrm, support_blend));
        }

        VERTEX = (inverse(MODEL_MATRIX) * vec4(world_pos, 1.0)).xyz;
        NORMAL = normalize(transpose(mat3(MODEL_MATRIX)) * world_nrm);
    } else {
        VERTEX = local_v;
    }

    v_world_pos = world_pos;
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
