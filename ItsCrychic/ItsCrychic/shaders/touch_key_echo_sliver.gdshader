shader_type canvas_item;
render_mode blend_mix;

// 余音声纹：一段两端衰减的阻尼正弦线，作命中幕的收尾（灰影被抹掉后剩下的那点声音）。
// 见 docs/mechanic-authoring.md 12.5。

instance uniform vec2 quad_size = vec2(120.0, 26.0);

// 本 shader 覆写 COLOR，modulate 不生效，透明度走这里。
instance uniform float alpha = 1.0;

uniform vec4 line_color : source_color = vec4(0.62, 0.64, 0.68, 1.0);

uniform float line_width = 2.2;

// 振幅占画布半高的比例与起伏道数。
uniform float wave_amplitude = 0.34;
uniform float wave_cycles = 2.2;

void fragment()
{
	vec2 px = (UV - 0.5) * quad_size;
	vec2 half_size = max(quad_size * 0.5, vec2(0.5));

	float t = clamp(px.x / half_size.x, -1.0, 1.0);
	// 阻尼包络：两端收干净，只留中间两三道起伏。
	float envelope = exp(-2.4 * abs(t));
	float offset = sin(t * wave_cycles * 3.14159265) * wave_amplitude * half_size.y * envelope;

	float distance = abs(px.y - offset);
	float line = 1.0 - smoothstep(line_width * 0.5, line_width * 0.5 + 1.4, distance);
	float ends = 1.0 - smoothstep(0.82, 1.0, abs(t));

	COLOR = vec4(line_color.rgb, line_color.a * alpha * line * ends);
}
