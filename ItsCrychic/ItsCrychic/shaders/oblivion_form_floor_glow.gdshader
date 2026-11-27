shader_type canvas_item;

// 遗忘形态满月期间落在脚下的极淡冷色反光：给常驻件一点接地，不做全屏闪光。

uniform vec4 glow_color : source_color = vec4(0.702, 0.949, 0.992, 1.0);
uniform float gain = 0.55;

void fragment()
{
	// UV 归一化后画布本身就是扁椭圆，这里的径向衰减直接读成地面上的光斑。
	vec2 p = (UV - 0.5) * 2.0;
	float d = length(p);
	float falloff = exp(-d * d * 2.4) * (1.0 - smoothstep(0.70, 1.0, d));
	COLOR = vec4(glow_color.rgb, falloff * gain) * COLOR;
}
