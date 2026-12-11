shader_type canvas_item;

// 遗忘形态的轨道牌影：半透明的记忆虚影——牌框 + 立绘窗 + 题签条，朝月亮的一侧被照亮。
// 纵深（大小/透明度/色相）由节点变换与 front 承担，牌面结构由这里承担。

// 0 = 月后段，1 = 月前段：决定填充对比、描边亮度与外晕宽度。
instance uniform float front = 0.5;
// 吞牌 / 补位时的额外亮度。
instance uniform float glow = 0.0;
// 秒：只用于缓慢掠过的高光，不做位移。
instance uniform float time = 0.0;
// 月轮方向（卡片局部空间）：朝向月亮的那条边更亮。
instance uniform vec2 light_dir = vec2(-1.0, 0.0);

uniform vec2 quad_size = vec2(52.0, 64.0);
uniform vec2 card_size = vec2(26.0, 37.0);
uniform float corner_radius = 2.2;
uniform float chamfer_cut = 5.0;
uniform vec4 tint : source_color = vec4(0.467, 0.6, 0.8, 1.0);
uniform vec4 edge_color : source_color = vec4(0.702, 0.949, 0.992, 1.0);
uniform vec4 accent_color : source_color = vec4(0.690, 0.094, 0.612, 1.0);

float sd_round_box(vec2 p, vec2 h, float radius)
{
	vec2 q = abs(p) - h + radius;
	return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
}

// 卡形：小圆角矩形 + 右上角一处斜切，读成卡牌而不是手机/文件夹图标。
float sd_card(vec2 p, vec2 h, float radius)
{
	float rounded = sd_round_box(p, h, radius);
	float chamfered = p.x - p.y - (h.x + h.y - chamfer_cut);
	return (p.x > 0.0 && p.y < 0.0) ? max(rounded, chamfered) : rounded;
}

void fragment()
{
	vec2 p = (UV - 0.5) * quad_size;
	vec2 h = card_size * 0.5;
	float d = sd_card(p, h, corner_radius);
	float coverage = 1.0 - smoothstep(-0.75, 0.75, d);

	// 朝月亮的方向：牌影是被月亮照到的，边缘亮度要跟着光源走。
	float facing = clamp(dot(normalize(p + vec2(0.0001)), normalize(light_dir + vec2(0.0001))), 0.0, 1.0);

	// 牌框：外轮廓往里的一圈，是卡牌最强的识别结构；按牌高取比例，牌影放大后结构不变。
	float frame_inset = card_size.y * 0.073;
	vec2 frame_h = h - vec2(frame_inset);
	float d_frame = sd_card(p, frame_h, max(corner_radius - 0.8, 0.6));
	float inner_coverage = 1.0 - smoothstep(-0.75, 0.75, d_frame);
	float frame_band = clamp(coverage - inner_coverage, 0.0, 1.0);

	// 立绘窗：牌框内、题签条以上的那块画心。
	float strip_top = h.y - card_size.y * 0.20;
	vec2 art_center = vec2(0.0, (-frame_h.y + strip_top) * 0.5);
	vec2 art_h = vec2(max(frame_h.x - 1.6, 1.0), max((strip_top + frame_h.y) * 0.5 - 1.6, 1.0));
	float art = (1.0 - smoothstep(-0.7, 0.7, sd_round_box(p - art_center, art_h, 1.0))) * coverage;

	// 题签条：立绘窗下方那条窄带。
	float strip = smoothstep(strip_top - 0.6, strip_top + 0.6, p.y) * inner_coverage;

	vec3 frame_color = mix(tint.rgb * 0.52, tint.rgb * 0.98, front);
	vec3 art_color = mix(tint.rgb * 0.34, tint.rgb * 0.78, front);
	vec3 strip_color = mix(tint.rgb * 0.62, tint.rgb * 1.05, front);

	// 立绘窗里的微光：一小片偏亮的月影，让「画心」不是一块平色。
	vec2 glint_center = art_center + vec2(-art_h.x * 0.35, -art_h.y * 0.35);
	float glint = exp(-length(p - glint_center) / (art_h.x * 0.62)) * art * (0.18 + 0.24 * front);
	vec3 art_face = mix(art_color, edge_color.rgb, glint * 0.55);

	vec3 face = frame_color;
	face = mix(face, art_face, art);
	face = mix(face, strip_color, strip);

	// 描边：外缘一圈亮线，朝月一侧更亮。
	float edge = smoothstep(-1.5, -0.3, d) * coverage;
	float edge_alpha = (0.30 + 0.55 * front) * (0.55 + 0.65 * facing);

	// 底面紫红细边：识别色只占一条边。
	float accent = smoothstep(-1.3, -0.3, d) * smoothstep(0.35, 0.86, p.y / h.y) * coverage;

	// 缓慢掠过的高光：玻璃感来自「光在移动」，不是整体加亮。
	float sweep = fract(time * 0.085);
	float sheen_pos = mix(-h.x * 2.2, h.x * 2.2, sweep);
	float sheen = exp(-pow((p.x * 0.62 + p.y - sheen_pos) / 3.4, 2.0)) * coverage
		* (0.09 + 0.12 * front);

	// 暗墨圈：落在亮背景（月面/浅色场景）上时靠它保住轮廓。
	float ink = exp(-pow((d - 0.7) / 1.0, 2.0)) * (1.0 - coverage);
	float halo = exp(-max(d, 0.0) / (3.6 - 1.6 * front)) * (1.0 - coverage)
		* (0.16 + 0.34 * front + 0.45 * glow);

	vec3 inner = face;
	inner = mix(inner, edge_color.rgb, edge * (0.45 + 0.55 * facing));
	inner += edge_color.rgb * sheen;
	inner = mix(inner, accent_color.rgb, accent * (0.55 + 0.40 * front));

	vec3 halo_color = mix(edge_color.rgb, tint.rgb, 0.45);
	vec3 rgb = mix(inner, halo_color, clamp(halo * 3.0, 0.0, 1.0));
	rgb = mix(rgb, vec3(0.02, 0.03, 0.06), clamp(ink * 0.9, 0.0, 0.85));

	// 牌框比立绘窗实、立绘窗要能透出后面的月亮，题签条居中；月后牌影整体压淡，不与月轮抢读。
	float base_alpha = mix(0.22 + 0.40 * front, 0.18 + 0.26 * front, art);
	base_alpha = max(base_alpha, strip * (0.26 + 0.20 * front));
	float alpha = max(max(base_alpha * coverage, edge * edge_alpha), max(halo, ink * 0.55));

	COLOR = vec4(rgb, alpha) * COLOR;
}
