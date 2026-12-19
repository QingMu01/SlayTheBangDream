shader_type canvas_item;
render_mode blend_mix, unshaded;

instance uniform vec2 quad_size = vec2(200.0, 164.0);
instance uniform float phase = 0.0;
instance uniform float intensity = 1.0;

uniform vec4 edge : source_color = vec4(0.29, 0.62, 1.0, 1.0);
uniform vec4 gold : source_color = vec4(1.0, 0.80, 0.40, 1.0);
uniform vec4 flash : source_color = vec4(1.0, 0.99, 0.86, 1.0);

float spark(vec2 p, vec2 size) {
	vec2 d = sqrt(p * p / (size * size) + 0.004);
	return 0.137 - d.x * d.y - 0.103 * (d.x + d.y);
}

void fragment() {
	vec2 p = (UV - 0.5) * quad_size;
	vec2 size = vec2(p.x > 0.0 ? 79.0 : 58.0, p.y < 0.0 ? 54.0 : 42.0);
	size *= vec2(1.0 + 0.11 * cos(phase), 1.0 - 0.20 * cos(phase));
	float turn = 0.84 + sin(phase) * 0.28;
	vec2 axis = vec2(cos(turn), sin(turn));
	vec2 q = vec2(dot(p, axis), dot(p, vec2(-axis.y, axis.x)));
	float shape = max(spark(p, size), spark(q, vec2(54.0, 46.0)) - 0.013);
	float distance_px = shape / max(fwidth(shape), 0.001);
	float alpha = smoothstep(-0.55, 0.65, distance_px);
	vec3 tint = mix(edge.rgb, gold.rgb, smoothstep(0.3, 3.4, distance_px));
	tint = mix(tint, flash.rgb, smoothstep(2.0, 5.8, distance_px));
	COLOR = vec4(tint, alpha * intensity);
}
