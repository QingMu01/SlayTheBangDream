shader_type canvas_item;
render_mode blend_mix, unshaded;

instance uniform vec2 quad_size = vec2(360.0, 300.0);
instance uniform float front_count = 1.0;
instance uniform float front_gap = 32.0;
instance uniform float half_height = 78.0;
instance uniform float bow = 24.0;
instance uniform float thickness = 8.0;
instance uniform float intensity = 1.0;

uniform bool compression = false;
uniform vec4 body : source_color = vec4(0.32, 0.48, 0.88, 1.0);
uniform vec4 edge : source_color = vec4(0.54, 0.89, 1.0, 1.0);
uniform vec4 light : source_color = vec4(0.96, 1.0, 1.0, 1.0);

void fragment() {
	vec2 p = (UV - 0.5) * quad_size;
	float best = -20.0;
	vec3 tint = vec3(0.0);
	for (int i = 0; i < 8; i++) {
		float lane = float(i);
		if (lane >= front_count) {
			break;
		}

		float rank = lane / max(front_count - 1.0, 1.0);
		float height = half_height * (1.0 - rank * 0.30);
		float y = p.y / height;
		float x = p.x + lane * front_gap;
		float width = thickness * (1.0 - rank * 0.24);
		float distance_px;
		if (compression) {
			// 压缩波环抱振动的弦，背面收细，给每次翻倍留出空隙。
			vec2 q = vec2((x + bow + y * bow * 0.26) / bow, y);
			float radius = length(q);
			vec2 normal = q / max(radius, 0.001);
			float slope = length(vec2(normal.x, (normal.y + normal.x * 0.26) * bow / height));
			distance_px = (radius - 1.0) * bow / max(slope, 0.10);
			width *= 0.12 + 0.88 * smoothstep(-0.76, 0.95, normal.x);
		} else {
			width *= sqrt(max(1.0 - y * y, 0.0));
			distance_px = x + bow * (0.81 * y * y + 0.13 * y);
		}

		float shape = 0.5 * width - abs(distance_px);
		if (!compression) {
			shape = min(shape, height - abs(p.y));
		}
		if (shape > best) {
			best = shape;
			float face = distance_px / max(1.0, width);
			tint = mix(body.rgb, edge.rgb, smoothstep(-0.47, 0.05, face));
			float highlight = 1.0 - smoothstep(0.05, 0.28, abs(face - 0.15));
			tint = mix(tint, light.rgb, highlight * smoothstep(0.8, 4.0, width));
		}
	}

	float aa = clamp(0.60 * fwidth(best), 0.58, 1.9);
	float alpha = smoothstep(-aa, aa, best);
	COLOR = vec4(tint, alpha * intensity);
}
