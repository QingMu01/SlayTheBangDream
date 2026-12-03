shader_type canvas_item;
render_mode blend_add;

// 窄亮芯：触键触点的暖白小核、压键亮芯、横向短亮边与抹键线共用。
// 局部 +x 是长轴，两端按 tip_ratio 收细，所以「竖芯」把整块画布转 90°。
// 见 docs/mechanic-authoring.md 12.5。

instance uniform vec2 quad_size = vec2(64.0, 8.0);

instance uniform float strength = 1.0;

uniform vec4 core_color : source_color = vec4(1.0, 0.945, 0.871, 1.0);

// 加色层的过曝余量：HDR 场景里亮过 1 才会晕开，峰值才压得住键面。
uniform float hdr_gain = 1.0;

// 横向（短轴）羽化宽度（px）。
uniform float edge_soft = 1.5;

// 两端收细占半长的比例。
uniform float tip_ratio = 0.30;

void fragment()
{
	vec2 px = (UV - 0.5) * quad_size;
	vec2 half_size = max(quad_size * 0.5, vec2(0.5));

	float lateral = 1.0 - smoothstep(half_size.y - edge_soft, half_size.y, abs(px.y));
	float longitudinal = 1.0 - smoothstep(half_size.x * (1.0 - tip_ratio), half_size.x, abs(px.x));

	// 中线最亮：亮芯是一条线，不是一块板。
	float hot = 1.0 - 0.55 * smoothstep(0.0, half_size.y, abs(px.y));

	COLOR = vec4(core_color.rgb * hdr_gain, clamp(core_color.a * strength * lateral * longitudinal * hot, 0.0, 1.0));
}
