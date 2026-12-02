shader_type spatial;

uniform sampler2D bark_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D bark_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D bark_roughness : filter_linear_mipmap, repeat_enable;

uniform vec3 shoot_green : source_color = vec3(0.24, 0.38, 0.14);
uniform float ambient_wetness : hint_range(0.0, 1.0) = 0.25;

void fragment() {
    // UV.x = around circumference, UV.y = cumulative arc length from root (fixed-anchor, zero sliding)
    vec2 uv = vec2(UV.x * 1.0, UV.y * 6.0);
    vec3 bark = texture(bark_albedo, uv).rgb;
    float bark_r = texture(bark_roughness, uv).r;

    // COLOR.r carries lignification (0 = green flexible shoot, 1 = woody bark)
    float lig = clamp(COLOR.r, 0.0, 1.0);
    vec3 col = mix(shoot_green, bark * 0.78, smoothstep(0.15, 0.85, lig));
    col *= mix(1.0, 0.64, ambient_wetness * 0.7);

    ALBEDO = col;
    NORMAL_MAP = texture(bark_normal, uv).rgb;
    NORMAL_MAP_DEPTH = mix(0.35, 1.1, lig);
    ROUGHNESS = mix(mix(0.45, bark_r, lig), 0.18, ambient_wetness * 0.65);
}
