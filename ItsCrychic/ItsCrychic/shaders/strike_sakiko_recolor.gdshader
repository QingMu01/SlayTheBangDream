shader_type canvas_item;
render_mode blend_mix;

// 只在斩击中心保留冷白刀芯，避免整片刀身发白抢过蓝边；
// 直接 modulate 乘蓝紫会让刀芯和粉边发灰。
uniform vec3 rim_color : source_color = vec3(0.561, 0.706, 0.91);
uniform float saturation_threshold : hint_range(0.0, 0.5) = 0.10;
uniform float saturation_softness : hint_range(0.01, 0.4) = 0.12;
uniform float rim_boost : hint_range(0.5, 1.5) = 1.0;
uniform float blue_rim_half_width : hint_range(0.01, 0.15) = 0.035;
uniform float blue_rim_softness : hint_range(0.001, 0.05) = 0.014;
uniform float blue_rim_edge_strength : hint_range(0.0, 1.0) = 0.28;
uniform float white_core_half_width : hint_range(0.01, 0.15) = 0.022;
uniform float white_core_softness : hint_range(0.001, 0.05) = 0.008;

void fragment() {
	vec4 tex = texture(TEXTURE, UV);
	float mx = max(max(tex.r, tex.g), tex.b);
	float mn = min(min(tex.r, tex.g), tex.b);
	float sat = mx - mn;

	vec3 white_core = vec3(mx);
	vec3 violet_rim = rim_color * mx * rim_boost;
	float rim_amount = smoothstep(saturation_threshold, saturation_threshold + saturation_softness, sat);
	float slash_center_distance = abs(dot(UV - vec2(0.5), vec2(0.7071068)));
	float blue_rim_band = 1.0 - smoothstep(
		blue_rim_half_width,
		blue_rim_half_width + blue_rim_softness,
		slash_center_distance);
	float blue_rim_strength = mix(blue_rim_edge_strength, 1.0, blue_rim_band);
	float core_band = 1.0 - smoothstep(
		white_core_half_width,
		white_core_half_width + white_core_softness,
		slash_center_distance);
	float white_amount = (1.0 - rim_amount) * core_band;
	vec3 color = mix(violet_rim * blue_rim_strength, white_core, white_amount);

	vec4 modulate = COLOR;
	COLOR = vec4(color * modulate.rgb, tex.a * modulate.a);
}
