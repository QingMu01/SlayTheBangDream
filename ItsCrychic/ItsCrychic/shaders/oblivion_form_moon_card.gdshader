shader_type canvas_item;

// 遗忘形态的轨道牌影：半透明记忆虚影，只有斜切角与一条分瓣纹，不放可读文字。
// 纵深（大小/透明度/色相）由节点变换承担，质感由这里承担。

// 0 = 月后段，1 = 月前段：决定填充对比与描边亮度。
instance uniform float front = 0.5;
// 吞牌 / 补位时的额外亮度。
instance uniform float glow = 0.0;

uniform vec2 quad_size = vec2(52.0, 64.0);
uniform vec2 card_size = vec2(24.0, 34.0);
uniform float chamfer = 5.5;
uniform vec4 tint : source_color = vec4(0.467, 0.6, 0.8, 1.0);
uniform vec4 edge_color : source_color = vec4(0.702, 0.949, 0.992, 1.0);
uniform vec4 accent_color : source_color = vec4(0.69, 0.094, 0.612, 1.0);

// 卡形：矩形 + 对角两处斜切（另两角保持直角），读成卡牌而不是胶囊。
float sd_card(vec2 p, vec2 h, float cut)
{
	vec2 q = abs(p);
	float box = max(q.x - h.x, q.y - h.y);
	if (p.x * p.y > 0.0) {
		return max(box, q.x + q.y - (h.x + h.y - cut));
	}
	return box;
}

void fragment()
{
	vec2 p = (UV - 0.5) * quad_size;
	vec2 h = card_size * 0.5;
	float d = sd_card(p, h, chamfer);
	float coverage = 1.0 - smoothstep(-0.75, 0.75, d);

	// 玻璃质感：上亮下暗，月前段整体更亮。
	float grad = clamp(p.y / h.y * 0.5 + 0.5, 0.0, 1.0);
	vec3 fill = mix(mix(tint.rgb * 0.78, tint.rgb * 1.35, front),
		mix(tint.rgb * 0.42, tint.rgb * 0.86, front), grad);
	float fill_alpha = 0.30 + 0.30 * front;

	// 描边：贴边的一道亮线，勾出轮廓。
	float edge = smoothstep(-2.3, -0.5, d) * coverage;
	float edge_alpha = 0.24 + 0.52 * front;

	// 底边紫红细边：识别色只占一条边，不铺满整张牌。
	float accent = edge * smoothstep(0.30, 0.85, p.y / h.y);

	// 顶边高光：玻璃感来自「上缘一道反光」，不是靠整体加亮。
	float catch_light = exp(-pow((p.y + h.y * 0.82) / 1.1, 2.0)) * coverage * (0.18 + 0.30 * front);

	// 一条简化分瓣纹，与月轮的分瓣同族。
	float seam = exp(-pow((p.y + h.y * 0.22) / 0.95, 2.0)) * coverage * (0.12 + 0.20 * front);

	// 外侧冷光：越靠前越亮，吞牌时再提一档。
	float halo = exp(-max(d, 0.0) / 3.4) * (1.0 - coverage)
		* (0.16 + 0.30 * front + 0.45 * glow);

	vec3 inner = mix(fill, edge_color.rgb, edge * 0.9);
	inner += edge_color.rgb * catch_light;
	float inner_alpha = max(fill_alpha * coverage, edge * edge_alpha);
	inner = mix(inner, accent_color.rgb, accent * (0.45 + 0.45 * front));
	inner += edge_color.rgb * seam;

	vec3 halo_color = mix(edge_color.rgb, tint.rgb, 0.45);
	vec3 rgb = mix(inner, halo_color, clamp(halo * 3.0, 0.0, 1.0));
	float alpha = max(inner_alpha, halo);

	COLOR = vec4(rgb, alpha) * COLOR;
}
