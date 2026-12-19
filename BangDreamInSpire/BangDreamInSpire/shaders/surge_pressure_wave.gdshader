shader_type canvas_item;
render_mode blend_mix, unshaded;

// 局部 +X 沿传播方向，画布跟随波前，远近目标共用相同的像素边宽。
instance uniform vec2 quad_size = vec2(360.0, 300.0);
instance uniform float front_count = 1.0;
instance uniform float front_gap = 32.0;
instance uniform float half_height = 110.0;
instance uniform float bow = 58.0;
instance uniform float thickness = 24.0;
instance uniform float split = 0.0;
instance uniform float speed_lines = 0.0;
instance uniform float intensity = 1.0;

uniform vec4 body : source_color = vec4(0.32, 0.48, 0.88, 1.0);
uniform vec4 edge : source_color = vec4(0.54, 0.89, 1.0, 1.0);
uniform vec4 light : source_color = vec4(0.96, 1.0, 1.0, 1.0);

float streak(vec2 p, float length_px, float offset) {
	float u = (p.x + offset) / length_px;
	return 1.7 * (1.0 - u * u) - abs(p.y - u * 1.2);
}

void fragment() {
	vec2 p = (UV - 0.5) * quad_size;
	float best = -10.0;
	vec3 tint = vec3(0.0);
	for (int i = 0; i < 8; i++) {
		float lane = float(i);
		if (lane >= front_count) {
			break;
		}

		float rank = lane / max(front_count - 1.0, 1.0);
		float height = half_height * (1.0 - rank * 0.22);
		float y = p.y / height;
		float spine = -lane * front_gap - bow * (0.81 * y * y + (0.13 - 0.18 * rank) * y);
		float depth = spine - p.x;
		// 弧尾圆收，保留相邻波峰之间的空隙。
		float taper = sqrt(max(1.0 - y * y, 0.0));
		float width = thickness * (1.0 - 0.24 * rank) * taper;
		width *= 0.90 + 0.1 * cos(7.0 * y + rank * 2.0);
		float gap = abs(y + 0.095 - 0.18 * rank) - 1.20 * split;
		float remaining = smoothstep(-0.28, 0.0, gap);
		float inside = 0.5 * width * remaining - abs(depth - 0.5 * width);
		float mask = min(inside, min(height - abs(p.y), (gap + 0.27) * height));

		if (mask > best) {
			best = mask;
			float face = depth / max(width, 1.0);
			vec3 color = mix(edge.rgb, body.rgb, smoothstep(0.32, 0.85, face));
			float highlight = 1.0 - smoothstep(0.08, 0.32, abs(face - 0.22 + 0.09 * y));
			tint = mix(color, light.rgb, highlight * (0.55 + 0.45 * taper));
		}
	}

	float aa = clamp(0.55 * fwidth(best), 0.75, 1.9);
	float alpha = smoothstep(-aa, aa, best) * (0.96 - 0.93 * split);
	if (speed_lines > 0.0) {
		float trail = max(streak(p + vec2(0.0, 36.0), 45.0, 94.0),
				streak(p - vec2(0.0, 13.0), 62.0, 108.0));
		trail = max(trail, streak(p - vec2(0.0, 49.0), 31.0, 84.0));
		tint = mix(edge.rgb, tint, alpha);
		alpha = max(alpha, smoothstep(-1.0, 1.0, trail) * speed_lines * 0.58);
	}
	COLOR = vec4(tint, alpha * intensity);
}
