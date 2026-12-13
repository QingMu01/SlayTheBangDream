shader_type canvas_item;
render_mode unshaded, blend_mix;

// 余音环绕件的合成：把 HDR SubViewport 的内容按 alpha 混合到主画布。
// 原本是 blend_add——整层只能加亮，深色圆牌在浅色背景上等于不存在（docs/vfx-authoring.md 5.1 第五条）。
// 改成 mix 后圆牌才真的压暗背景、给白色字形一个底。
// 主画布与 SubViewport 都是线性空间（project.godot 的 viewport/hdr_2d=true），采样值直接输出，
// 不再做 linear→sRGB 转换——原实现转了一次，在线性画布上等于把颜色整体提亮一档。
// 见 docs/mechanic-authoring.md 12.2。

varying vec4 vertex_color;

void vertex() {
	vertex_color = COLOR;
}

void fragment() {
	vec4 viewport_color = texture(TEXTURE, UV);
	COLOR = vec4(max(viewport_color.rgb, vec3(0.0)) * vertex_color.rgb,
			viewport_color.a * vertex_color.a);
}
