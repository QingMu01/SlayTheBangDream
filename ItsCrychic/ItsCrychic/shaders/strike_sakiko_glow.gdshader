shader_type canvas_item;
render_mode blend_add;

// 将加法辉光限制在白芯周围，避免整片刀身被辉光推亮；
// 不能改用 CanvasItemMaterial(ADD) + 紫色 modulate，否则粉色边会变成偏红的灰紫。
uniform vec3 glow_color : source_color = vec3(0.467, 0.6, 0.8);
uniform float intensity : hint_range(0.5, 2.5) = 0.70;
uniform float glow_core_half_width : hint_range(0.01, 0.15) = 0.028;
uniform float glow_core_softness : hint_range(0.001, 0.05) = 0.010;

void fragment() {
	vec4 tex = texture(TEXTURE, UV);
	float mx = max(max(tex.r, tex.g), tex.b);
	float slash_center_distance = abs(dot(UV - vec2(0.5), vec2(0.7071068)));
	float glow_band = 1.0 - smoothstep(
		glow_core_half_width,
		glow_core_half_width + glow_core_softness,
		slash_center_distance);
	vec4 modulate = COLOR;
	COLOR = vec4(
		glow_color * mx * intensity * glow_band * modulate.rgb,
		tex.a * modulate.a * glow_band);
}
