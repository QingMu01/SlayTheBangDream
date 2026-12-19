shader_type canvas_item;
render_mode blend_mix, unshaded;

instance uniform vec2 quad_size = vec2(424.0, 268.0);
instance uniform float phase = 0.0;
instance uniform float intensity = 1.0;

uniform vec4 blue : source_color = vec4(0.29, 0.46, 0.90, 1.0);
uniform vec4 ice : source_color = vec4(0.52, 0.91, 1.0, 1.0);
uniform vec4 flash : source_color = vec4(1.0, 0.985, 0.82, 1.0);

float pulse(vec2 p) {
	vec2 axis = p / vec2(p.x > 0.0 ? 106.0 : 89.0, p.y > 0.0 ? 52.0 : 64.0);
	vec2 d = sqrt(axis * axis + 0.0030);
	return 0.123 - d.x * d.y - 0.10 * (d.x + d.y);
}

void fragment() {
	vec2 p = (UV - 0.5) * quad_size;
	float center = pulse(p);
	float turn = 0.91 + sin(phase) * 0.24;
	vec2 axis = vec2(cos(turn), sin(turn));
	vec2 q = vec2(dot(p, axis), dot(p, vec2(-axis.y, axis.x)));
	float glint = pulse(q / vec2(0.60, 0.86));
	float shape = max(center, glint);
	float distance_px = shape / max(fwidth(shape), 0.001);
	float alpha = smoothstep(-0.6, 0.7, distance_px);
	vec3 edge = mix(blue.rgb, ice.rgb, smoothstep(-0.1, 2.2, distance_px));
	vec3 gold = vec3(1.0, 0.61, 0.21);
	vec3 color = mix(edge, gold, smoothstep(0.0, 0.025, glint - center));
	color = mix(color, flash.rgb, smoothstep(2.0, 6.2, distance_px));
	COLOR = vec4(color, alpha * intensity);
}
