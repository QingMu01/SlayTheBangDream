shader_type canvas_item;
render_mode blend_mix;

// 余音环绕件的深色圆牌：垫在白色字形之下，给它一个在任意底色上都读得出的底。
// 纯加法的发光音符在浅色背景上只剩一团白雾（docs/vfx-authoring.md 5.1 第五条），
// 深色牌 + 冷白描边让「数得清是几枚」成立。见 docs/mechanic-authoring.md 12.2。

// 画布尺寸（px，节点局部坐标）：与 ColorRect 的 size 成对写入。
instance uniform vec2 quad_size = vec2(88.0, 88.0);

// 整片透明度：随音符一起淡入淡出。
instance uniform float alpha = 1.0;

uniform vec4 plate_color : source_color = vec4(0.055, 0.102, 0.267, 0.85);
uniform vec4 rim_color : source_color = vec4(0.918, 0.949, 1.0, 0.90);

// 描边宽度（px，局部坐标）。
uniform float rim_width = 4.0;

void fragment()
{
	vec2 p = (UV - 0.5) * quad_size;
	float radius = min(quad_size.x, quad_size.y) * 0.5 - rim_width - 1.0;

	float plate = 1.0 - smoothstep(radius - 1.0, radius + 1.0, length(p));
	float outer = 1.0 - smoothstep(radius + rim_width - 1.0, radius + rim_width + 1.0, length(p));
	float rim = clamp(outer - plate, 0.0, 1.0);

	vec3 rgb = mix(plate_color.rgb, rim_color.rgb, rim);
	float a = max(plate * plate_color.a, rim * rim_color.a);

	COLOR = vec4(rgb, a * alpha);
}
