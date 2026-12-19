shader_type canvas_item;
render_mode blend_mix, unshaded;

instance uniform vec2 quad_size = vec2(368.0, 240.0);
instance uniform float phase = 0.0;
instance uniform float release = 0.2;
instance uniform float count = 7.0;
instance uniform bool finale = false;

uniform vec4 gold : source_color = vec4(1.0, 0.68, 0.24, 1.0);
uniform vec4 ice : source_color = vec4(0.39, 0.76, 1.0, 1.0);
uniform vec4 flash : source_color = vec4(1.0, 1.0, 0.84, 1.0);

// 每个方向只计算所在扇区的一粒火星，偏移和初速在整段动画内固定。
vec4 sparks(vec2 p, float angle, float seed, float amount, float age, float reach) {
	float step_angle = TAU / amount;
	float index = floor((angle + seed) / step_angle);
	vec3 noise = fract((mod(index, amount) + seed) * vec3(0.618, 0.347, 0.771));
	float turn = (index + 0.26 + 0.48 * noise.x) * step_angle - seed;
	vec2 axis = vec2(cos(turn), sin(turn));
	float t = clamp((age - noise.z * 0.055) * (1.0 + 0.45 * noise.y), 0.0, 1.0);
	float travel = 1.0 - pow(1.0 - t, 3.6);
	float radius = 29.0 + (61.0 + 60.0 * noise.y) * reach * travel;
	float along = dot(p, axis) - radius;
	float across = dot(p, vec2(-axis.y, axis.x));
	float width = (4.5 + 5.1 * noise.z) * (1.0 - 0.88 * t);
	float extent = (13.0 + 28.0 * noise.y) * (1.0 - 0.84 * t);
	float shape = width * (1.0 - abs(along / (along < 0.0 ? extent : extent * 0.52))) - abs(across);
	float alpha = smoothstep(-1.0, 1.0, shape) * smoothstep(0.0, 0.09, t) * (1.0 - smoothstep(0.55, 1.0, t));
	vec3 tint = mix(noise.x > 0.43 ? gold.rgb : ice.rgb, flash.rgb, smoothstep(0.4, 3.2, shape) * (1.0 - t));
	return vec4(tint, alpha);
}

void fragment() {
	vec2 p = (UV - 0.5) * quad_size;
	p.y = (p.y - 9.0 * release * release) * (finale ? 1.95 : 1.51);
	float angle = dot(p, p) < 0.0001 ? 0.0 : atan(p.y, p.x);
	vec4 flare = sparks(p, angle, phase, count, release, 1.0);
	if (finale) {
		vec4 outer = sparks(p, angle, phase + 2.1, 8.0, (release - 0.15) * 1.20, 1.22);
		flare = mix(flare, outer, step(flare.a, outer.a));
	}
	COLOR = flare;
}
