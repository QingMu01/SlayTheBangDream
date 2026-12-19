shader_type canvas_item;
render_mode blend_mix, unshaded;

instance uniform vec2 quad_size = vec2(332.0, 220.0);
instance uniform float phase = 0.0;
instance uniform float release = 0.0;
instance uniform float intensity = 1.0;

uniform vec4 blue : source_color = vec4(0.26, 0.48, 0.92, 1.0);
uniform vec4 ice : source_color = vec4(0.79, 0.96, 1.0, 1.0);

void fragment() {
	vec2 p = (UV - 0.5) * quad_size;
	vec2 q = p / vec2(1.25, 0.81);
	float radius = length(q);
	vec2 direction = q / max(radius, 1.0);
	float spread = 1.0 - (1.0 - release) * (1.0 - release);
	float turn = phase + 0.92 * release;
	vec2 axis = vec2(cos(turn), sin(turn));
	float side = dot(axis, direction);
	float tilt = dot(vec2(-axis.y, axis.x), direction);
	float ripple = 7.0 * side + 14.0 * side * tilt;
	float rim = radius - (32.0 + 78.0 * spread) + ripple;
	float echo = rim + 21.0 + 10.0 * side - 7.0 * tilt;
	// 压缩处亮，稀疏处逐渐断开，反射纹从另一侧显现。
	float width = (-0.14 + 1.32 * side * side + 0.52 * tilt - 0.52 * release) * 5.4;
	float front = width - abs(rim);
	float back = (0.15 - side - 0.55 * tilt - 0.61 * release) * 3.4 - abs(echo);
	float edge = max(front, back);
	float aa = clamp(0.6 * fwidth(edge), 0.74, 1.7);
	float alpha = smoothstep(-aa, aa, edge);
	vec3 tint = mix(blue.rgb, ice.rgb, smoothstep(-5.0, 2.0, front > back ? rim : echo));
	COLOR = vec4(tint, alpha * intensity * (front > back ? 0.89 : 0.70));
}
