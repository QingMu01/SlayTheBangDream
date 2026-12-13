shader_type canvas_item;
render_mode blend_mix;

// 余音环绕件：玻璃球徽章。球里封着一枚白色音符。
// 与震荡 / 激荡 / 触键飞回来的回波球是同一种视觉单元（深蓝球体 + 亮薄壳 + 内环 + 两处斜向高光），
// 区别只在于回波球里是一团热核、这里是一枚音符——「余音」从一个视觉单元贯穿到另一个。
// 单层 MIX：球体本身是深色体，在浅色背景上有轮廓；高光只做亮部，不靠加法铺光晕。
// 见 docs/mechanic-authoring.md 12.2。

// 画布尺寸（px，节点局部坐标）：与 ColorRect 的 size 成对写入。
instance uniform vec2 quad_size = vec2(167.0, 167.0);

// 整片透明度：随音符一起淡入淡出。
instance uniform float alpha = 1.0;

// 呼吸相位：驱动壳半径起伏与内环脉动——常驻件必须是活的。
instance uniform float phase = 0.0;

uniform vec4 body_color : source_color = vec4(0.070, 0.133, 0.376, 1.0);
uniform vec4 shell_color : source_color = vec4(0.60, 0.76, 1.0, 1.0);
uniform vec4 glint_color : source_color = vec4(0.95, 0.98, 1.0, 1.0);

// 球体不透明度：留一点透，底下的角色才不会被挖成一个死洞。
uniform float body_alpha = 0.88;

// 薄壳宽度（归一化半径）。
uniform float shell_width = 0.045;

// 球外柔光：收在球径 1.25 倍以内（画布本身就卡在这里），相邻球不连通。
uniform float glow_gain = 0.18;

void fragment()
{
	vec2 p = (UV - 0.5) * quad_size;
	float rn = length(p) / max(quad_size.x * 0.5, 0.0001);
	float angle = atan(p.y, p.x);

	// 壳半径占画布半边的比例；呼吸时轻微起伏。
	float shell_radius = 0.80 * (1.0 + 0.03 * sin(phase * 6.2831853));

	// 球体：中心略亮、边缘压深，给出体积而不是一块平涂的圆。
	float body = 1.0 - smoothstep(shell_radius - 0.04, shell_radius + 0.02, rn);
	float inner = exp(-pow(rn / (shell_radius * 0.62), 2.0));
	vec3 body_rgb = mix(body_color.rgb * 0.72, body_color.rgb * 1.25, inner);

	// 薄壳：球的唯一硬边。
	float shell = exp(-pow((rn - shell_radius) / shell_width, 2.0));

	// 内环：随呼吸脉动，壳内不是空的。
	float inner_ring = exp(-pow((rn - shell_radius * 0.58) / 0.05, 2.0))
			* (0.22 + 0.10 * cos(phase * 12.566371));

	// 斜向高光：主光斑随呼吸摆动 + 对侧弱斑。
	float glint_main = exp(-pow((rn - shell_radius * 0.84) / 0.07, 2.0))
			* pow(max(cos(angle - 2.35 + sin(phase * 9.424778) * 0.2), 0.0), 7.0);
	float glint_weak = exp(-pow((rn - shell_radius * 0.62) / 0.06, 2.0))
			* pow(max(cos(angle + 1.15), 0.0), 14.0) * 0.35;

	// 球外柔光：只在球体之外，强度压低。
	float glow = exp(-pow(max(rn - shell_radius, 0.0) / 0.08, 2.0)) * glow_gain * (1.0 - body);

	vec3 rgb = body_rgb * body;
	rgb = mix(rgb, shell_color.rgb, clamp(shell + inner_ring, 0.0, 1.0) * 0.85);
	rgb = mix(rgb, glint_color.rgb, clamp(glint_main + glint_weak, 0.0, 1.0));
	rgb += shell_color.rgb * glow;

	float a = max(body * body_alpha,
			max(clamp(shell + inner_ring + glint_main + glint_weak, 0.0, 1.0), glow));

	// 画布边缘羽化，柔光不会在画布边留硬切。
	float border = min(min(UV.x, 1.0 - UV.x), min(UV.y, 1.0 - UV.y));
	a *= smoothstep(0.0, 0.08, border);

	COLOR = vec4(rgb, a * alpha);
}
