shader_type spatial;

uniform int locomotion_mode = 0; // 0=crawl, 1=burrow, 2=swim, 3=fly

void vertex() {
    float phase = INSTANCE_CUSTOM.r + TIME * (locomotion_mode == 3 ? 28.0 : (locomotion_mode == 2 ? 9.0 : 5.5));
    if (locomotion_mode == 2) {
        // Sinusoidal aquatic swim undulation along body Z/Y
        VERTEX.x += sin(phase + VERTEX.z * 6.0) * 0.08 * abs(VERTEX.z);
    } else if (locomotion_mode == 3) {
        // High-frequency wing flutter on lateral vertices
        float wing = smoothstep(0.15, 0.45, abs(VERTEX.x));
        VERTEX.y += sin(phase) * 0.28 * wing;
    } else {
        // Subtle peristaltic crawl/gait pulse
        VERTEX.y += sin(phase + VERTEX.z * 5.0) * 0.03;
    }
}

void fragment() {
    ALBEDO = COLOR.rgb;
    ROUGHNESS = locomotion_mode == 2 ? 0.12 : 0.26;
    CLEARCOAT = locomotion_mode == 3 ? 0.15 : 0.62;
    CLEARCOAT_ROUGHNESS = 0.14;
}
