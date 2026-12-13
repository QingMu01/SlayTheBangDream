shader_type canvas_item;
render_mode blend_mix;

// 琴键切片：navy 侧壁 + 键面（顶面明暗、前缘唇边、竖向反光、微透视）。长/短键、暖桃实体与迟到灰影
// 共用一支 shader，只换材质色。抹除沿局部 -x → +x 推进，用于灰影被横向抹键线扫掉；见 docs/mechanic-authoring.md 12.5。

// 画布尺寸（px）：圆角、侧壁、唇边都按像素算，必须与 ColorRect 的 size 成对写入。
instance uniform vec2 quad_size = vec2(120.0, 160.0);

// 0 = 完整，1 = 从左向右整片抹掉。
instance uniform float wipe = 0.0;

// 整片透明度：本 shader 覆写 COLOR，modulate 不会生效，淡入淡出必须走这里。
instance uniform float alpha = 1.0;

// 逐键微差：五枚同色键片完全一致会读成矢量 UI。
instance uniform vec4 tint = vec4(1.0);

// 键面瞬亮 0..1：命中峰值那两帧把键面推向暖白，峰值不依赖 HDR 过曝。
instance uniform float flash = 0.0;

uniform vec4 body_color : source_color = vec4(0.070, 0.133, 0.376, 1.0);

uniform vec4 face_color : source_color = vec4(1.0, 0.722, 0.522, 1.0);

uniform vec4 lip_color : source_color = vec4(0.906, 0.588, 0.400, 1.0);

// 侧壁厚度（px）：键的厚度靠它，浅色背景上的轮廓也靠它。
uniform float rim = 3.0;

uniform float top_radius = 2.0;

uniform float bottom_radius = 7.0;

// 前缘唇边占键面高度的比例，以及唇边分界线的压深程度。
uniform float lip_ratio = 0.12;

uniform float lip_line = 0.22;

// 唇边上沿与顶缘的受光细线：让前缘与远端读成倒角，而不是贴上去的色带。
uniform float lip_glint = 0.08;

uniform float top_glint = 0.14;

// 顶面明暗：顶部受光提亮、底部压深。
uniform float face_shade = 0.08;

// 竖向反光带强度、位置（占半宽比例，负值偏左）与带宽。
uniform float sheen = 0.045;

uniform float sheen_offset = -0.18;

uniform float sheen_width = 0.85;

// 透视收缩：顶部相对底部窄多少（0 = 不收缩）。
uniform float taper = 0.05;

uniform float edge_soft = 1.0;

uniform float wipe_soft = 2.0;

float RoundBox(vec2 p, vec2 half_size, float radius)
{
	vec2 q = abs(p) - half_size + radius;
	return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
}

void fragment()
{
	vec2 raw = (UV - 0.5) * quad_size;
	vec2 half_size = max(quad_size * 0.5, vec2(0.5));

	// 越靠下越宽：键片微微前倾，才不会读成一块贴着身体的矩形。
	float down = clamp((raw.y + half_size.y) / max(quad_size.y, 1.0), 0.0, 1.0);
	vec2 px = vec2(raw.x / mix(1.0 - taper, 1.0, down), raw.y);

	float radius_outer = raw.y > 0.0 ? bottom_radius : top_radius;
	float shape = 1.0 - smoothstep(-edge_soft, edge_soft,
			RoundBox(px, half_size - edge_soft, radius_outer));

	vec2 face_half = half_size - edge_soft - rim;
	float radius_face = raw.y > 0.0 ? max(bottom_radius - rim, 0.0) : max(top_radius * 0.5, 0.0);
	float face = face_half.x > 0.5 && face_half.y > 0.5
			? 1.0 - smoothstep(-edge_soft, edge_soft, RoundBox(px, face_half, radius_face))
			: 0.0;

	// 侧壁：底缘再压深一档，读成键的厚度而不是描边。
	vec3 body = body_color.rgb * mix(0.80, 1.08, 1.0 - down);

	// 键面：自上而下由亮到深，前缘单独一档唇边，用一条细线分开。
	float face_top = -half_size.y + edge_soft + rim;
	float face_span = max(quad_size.y - 2.0 * (edge_soft + rim), 1.0);
	float v = clamp((raw.y - face_top) / face_span, 0.0, 1.0);

	vec3 face_rgb = face_color.rgb * mix(1.0 + face_shade * 0.55, 1.0 - face_shade, v);
	float lip_start = 1.0 - lip_ratio;
	float lip = smoothstep(lip_start - 0.015, lip_start + 0.015, v);
	face_rgb = mix(face_rgb, lip_color.rgb * mix(1.0, 0.94, v), lip);

	float line_distance = abs(raw.y - (face_top + face_span * lip_start));
	float line = 1.0 - smoothstep(0.4, 1.4, line_distance);
	face_rgb *= 1.0 - lip_line * line;
	float glint = 1.0 - smoothstep(0.0, 1.6, abs(line_distance - 1.6));
	face_rgb += face_color.rgb * lip_glint * glint;

	float top_line = 1.0 - smoothstep(0.0, 1.5, abs(raw.y - (face_top + 0.7)));
	face_rgb += face_color.rgb * top_glint * top_line;

	// 用乘法而不是 pow(x, 2.0)：x 为负时 GLSL 的 pow 未定义，会在反光带中心画出一条硬缝。
	float band_x = (raw.x - half_size.x * sheen_offset) / max(half_size.x * sheen_width, 0.5);
	float band = exp(-band_x * band_x);
	face_rgb += face_color.rgb * sheen * band * (1.0 - v * 0.45);

	vec3 rgb = mix(body, face_rgb, face) * tint.rgb;
	// 瞬亮：只提键面与唇边，侧壁保持深色，轮廓不跟着洗白；强度留一半，暖桃色相不能丢。
	rgb = mix(rgb, vec3(1.0, 0.96, 0.90), flash * 0.40 * face);
	float base_alpha = mix(body_color.a, face_color.a, face);

	// 抹键锋面沿 x 从左向右推进：锋面左侧（已扫过）消隐，右侧保留。
	float frontier = mix(-half_size.x - wipe_soft, half_size.x + wipe_soft, wipe);
	float kept = smoothstep(frontier - wipe_soft, frontier + wipe_soft, raw.x);

	COLOR = vec4(rgb, base_alpha * alpha * shape * kept);
}
