shader_type canvas_item;
render_mode blend_mix;

// 琴键切片：深 navy 底形、暖桃键面与迟到灰影共用一支付色 shader，只换材质色。
// 抹除沿局部 -y → +y 推进，用于迟到影被一条横向抹键线扫掉；见 docs/mechanic-authoring.md 12.5。

// 画布尺寸（px）：圆角与羽化都按像素算，必须与 ColorRect 的 size 成对写入。
instance uniform vec2 quad_size = vec2(120.0, 120.0);

// 0 = 完整，1 = 从上方整片抹掉。
instance uniform float wipe = 0.0;

// 整片透明度：本 shader 覆写 COLOR，modulate 不会生效，淡入淡出必须走这里。
instance uniform float alpha = 1.0;

uniform vec4 fill_color : source_color = vec4(1.0);


uniform float corner_radius = 4.0;

// 画布边缘羽化：色块没有透明贴图，靠它在缩放后抗锯齿。
uniform float edge_soft = 1.0;

// 抹除锋面的软度（px）。
uniform float wipe_soft = 2.0;

float RoundBox(vec2 p, vec2 half_size, float radius)
{
	vec2 q = abs(p) - half_size + radius;
	return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
}

void fragment()
{
	vec2 px = (UV - 0.5) * quad_size;
	vec2 half_size = max(quad_size * 0.5 - edge_soft, vec2(0.5));
	float radius = min(corner_radius, min(half_size.x, half_size.y));
	float distance = RoundBox(px, half_size, radius);
	float shape = 1.0 - smoothstep(-edge_soft, edge_soft, distance);

	float frontier = mix(-half_size.y - wipe_soft, half_size.y + wipe_soft, wipe);
	float kept = smoothstep(frontier - wipe_soft, frontier + wipe_soft, px.y);

	COLOR = vec4(fill_color.rgb, fill_color.a * alpha * shape * kept);
}
