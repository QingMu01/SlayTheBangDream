shader_type canvas_item;
render_mode blend_mix, unshaded;

// 跨过目标时沿用累计路程，保证不同长度的弦段同相。
instance uniform vec4 span = vec4(0.0, 540.0, 0.0, 224.0);
instance uniform vec3 progress = vec3(572.0, 1.0, 0.0);
instance uniform float level = 0.0;
instance uniform float amplitude = 54.0;

uniform vec4 body : source_color = vec4(0.25, 0.45, 0.88, 1.0);
uniform vec4 ice : source_color = vec4(0.45, 0.85, 1.0, 1.0);
uniform vec4 light : source_color = vec4(0.98, 1.0, 0.95, 1.0);

float stroke(float distance_px, float radius) {
	float aa = max(0.85, 0.6 * fwidth(distance_px));
	return 1.0 - smoothstep(radius - aa, radius + aa, abs(distance_px));
}

void fragment() {
	float x = UV.x * span.y;
	float s = span.x + x;
	float rise = span.z;
	float y = (UV.y - 0.5) * span.w - rise * (smoothstep(0.0, 1.0, UV.x) - 0.5);
	float ahead = progress.x - s;
	float tail = progress.z;
	float head = smoothstep(0.0, 52.0, ahead);
	float ramp = min(99.0, span.y * 0.38);
	float envelope = smoothstep(0.0, ramp, min(x, span.y - x)) * head;
	float peak = 1.0 - smoothstep(54.0, 410.0, ahead);
	float amplitude_px = amplitude * envelope * (0.85 + 0.49 * peak) * (1.0 - 0.88 * tail);
	float frequency = level > 0.0 ? max(0.025, TAU / max(span.y, 125.0)) : 0.025;
	float phase = s * frequency - 7.0 * progress.y - tail * 3.8;
	float fundamental = sin(phase);
	float overtone = sin(phase * 2.0 + 0.6);
	float main_y = amplitude_px * (fundamental + 0.21 * overtone);
	float echo_y = amplitude_px * (-0.68 * fundamental + 0.19 * overtone);
	// 只让声源一端淡出，避免前一段较短时在两段之间留下缺口。
	float source = 1.0;
	if (span.x == 0.0) {
		float release = smoothstep(0.40, 1.0, progress.y);
		source = mix(1.0, smoothstep(0.0, min(230.0, span.y * 0.35), x), release);
	}
	float strength = source * (0.62 + 0.38 * peak) * (1.0 - smoothstep(0.0, 0.41, tail));
	float thickness = (2.0 + (4.5 * abs(fundamental) + 1.6 * peak) * envelope) * (1.0 - 0.8 * tail);

	float face = y - main_y;
	thickness *= 1.0 + 0.48 * abs(cos(phase)) * envelope;
	float main_wave = stroke(face, thickness);
	float highlight = stroke(face + thickness * 0.26, thickness * 0.42);
	float echo = stroke(y - echo_y, 1.15 + 1.6 * envelope * abs(fundamental));
	float between = (y - echo_y) / max(abs(main_y - echo_y), 1.0) * sign(main_y - echo_y);
	float silk = smoothstep(0.0, 0.98, between) * (1.0 - smoothstep(0.98, 1.0, between));
	vec3 color = mix(body.rgb, ice.rgb, 0.5 + 0.5 * echo);
	color = mix(color, mix(ice.rgb, body.rgb, smoothstep(-1.0, thickness, face)), main_wave);
	color = mix(color, light.rgb, highlight * 0.97);
	float alpha = max(main_wave, max(echo * 0.85, silk * 0.38));
	if (level > 0.0) {
		float harmonic = amplitude_px * sin(phase * 2.0 + progress.y) * 0.58;
		float gold = stroke(y - harmonic, 1.45 + 0.48 * level) * envelope;
		color = mix(color, vec3(1.0, 0.84, 0.42), gold);
		alpha = max(alpha, gold);
	}
	COLOR = vec4(color, alpha * head * strength);
}
