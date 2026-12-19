shader_type canvas_item;
render_mode blend_mix, unshaded;

instance uniform vec2 quad_size = vec2(292.0, 180.0);
instance uniform float phase = 0.0;
instance uniform float release = 0.0;
instance uniform float intensity = 1.0;

uniform vec4 blue : source_color = vec4(0.27, 0.48, 0.94, 1.0);
uniform vec4 ice : source_color = vec4(0.53, 0.91, 1.0, 1.0);
uniform vec4 flash : source_color = vec4(1.0, 0.98, 0.81, 1.0);

float stroke(float distance_px, float radius) {
	float aa = max(0.85, 0.6 * fwidth(distance_px));
	return 1.0 - smoothstep(radius - aa, radius + aa, abs(distance_px));
}

void fragment() {
	vec2 p = (UV - 0.5) * quad_size;
	float wave = p.x * (0.056 + 0.016 * sin(phase));
	float envelope = 1.0 - smoothstep(0.0, 122.0, abs(p.x + 16.0 * sin(phase)));
	float t = release * 9.0 + 1.06 * cos(phase);
	// 节点固定，两组波腹以不同频率回弹。
	float height = (1.0 - release) * envelope;
	float fundamental = 55.0 * sin(wave) * cos(t - 1.52);
	float overtone = 12.0 * sin(2.0 * wave) * cos(t * 2.0 + phase);
	float y1 = height * (fundamental + overtone);
	float y2 = height * (-0.7 * fundamental + overtone);
	float taper = 1.0 - smoothstep(76.0, 130.0, abs(p.x));
	float slope = abs(cos(wave) * cos(t - 1.52));
	float width = (2.1 + (8.6 + 8.0 * slope) * height) * taper;
	float line = stroke(p.y - y1, width);
	float crest = stroke(p.y - y1 + width * 0.15, width * 0.51);
	float reflection = stroke(p.y - y2, width * 0.40);
	float core = (1.0 - smoothstep(0.46, 1.0, length(p / vec2(29.0, 20.0)))) * (1.0 - smoothstep(0.07, 0.42, release));
	vec3 tint = mix(blue.rgb, ice.rgb, max(line, reflection * 0.70));
	tint = mix(tint, flash.rgb, max(core, crest * (0.48 + 0.52 * envelope)));
	COLOR = vec4(tint, max(max(line, reflection * 0.73), core) * taper * intensity);
}
