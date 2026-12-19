shader_type canvas_item;
render_mode blend_mix, unshaded;

instance uniform vec2 quad_size = vec2(424.0, 268.0);
instance uniform float release = 0.0;
instance uniform float intensity = 1.0;

uniform vec4 blue : source_color = vec4(0.32, 0.48, 0.88, 1.0);
uniform vec4 ice : source_color = vec4(0.54, 0.89, 1.0, 1.0);
uniform vec4 flash : source_color = vec4(1.0, 0.985, 0.86, 1.0);

// 弦振沿来波方向铺开，四角用连续曲线收圆。
float pulse(vec2 p) {
	vec2 axis = p / vec2(p.x > 0.0 ? 116.0 : 96.0, p.y > 0.0 ? 53.0 : 67.0);
	vec2 d = sqrt(axis * axis + 0.0021);
	return (0.123 - d.x * d.y - 0.10 * (d.x + d.y)) * 124.0;
}

void fragment() {
	vec2 p = (UV - 0.5) * quad_size;
	p = mat2(vec2(0.986, 0.166), vec2(-0.166, 0.986)) * p;

	// 音爆外沿分成相对的两段，给命中点和穿出的弧波留空。
	vec2 q = p / vec2(1.26, 0.80);
	float radius = length(q);
	vec2 direction = q / max(radius, 1.0);
	float turn = 0.57 + 0.48 * release;
	float sweep = dot(direction, vec2(cos(turn), sin(turn)));
	float weight = max(sweep, -sweep * 0.9);
	float rim = radius - (67.0 + 39.0 * release) + direction.y * 8.0 - 4.0 * sweep;
	float arc = (weight - 0.53 - 0.28 * release) * 14.0 - abs(rim);
	float outer = smoothstep(-1.4, 0.9, arc) * 0.78;
	vec3 ring = mix(blue.rgb, ice.rgb, smoothstep(-5.5, 0.0, rim));
	ring = mix(ring, flash.rgb, smoothstep(-1.0, 4.0, rim) * weight * 0.8);

	float spark = pulse(p / max(1.0 - release * 1.1, 0.1));
	float aa = clamp(0.65 * fwidth(spark), 0.65, 2.0);
	float core = smoothstep(-1.5 * aa, aa, spark) * (1.0 - smoothstep(0.18, 0.75, release));
	vec3 color = mix(blue.rgb, ice.rgb, smoothstep(-1.0, 2.5, spark));
	color = mix(color, flash.rgb, smoothstep(1.6, 5.8, spark));
	COLOR = vec4(mix(ring, color, core), max(core, outer) * intensity);
}
