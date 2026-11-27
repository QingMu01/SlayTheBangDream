shader_type canvas_item;

// 遗忘形态的月轮：分瓣圆盘 + 月面质感（月海 / 环形山）+ 软终止线 + 月缘与冷光。
// 观感语义见 docs/oblivion-form-vfx-design.md；层结构与参数口径见 docs/mechanic-authoring.md 12.5。

// 照亮比例 0（朔）..1（满）：决定终止线椭圆的半轴。
instance uniform float phase = 0.0;
// 月面亮度档位（呼吸 / 满月峰值）。
instance uniform float face_glow = 1.0;
// 分瓣接缝、终止线暖光的接通程度（吞牌时拉高）。
instance uniform float seam_glow = 0.0;
// 重复施加的月缘轻亮。
instance uniform float rim_flash = 0.0;
// 满月三重薄月缘：1 → 0 的衰减量。
instance uniform float burst = 0.0;
// 吞牌接触线与触点：0..1。
instance uniform float contact = 0.0;
instance uniform vec2 contact_dir = vec2(-1.0, 0.0);

// 画布边长（px）；月轮直径取其中约 47%，其余留给光晕与三重月缘。
uniform vec2 quad_size = vec2(150.0, 150.0);
uniform float radius_px = 35.0;

uniform vec4 plate_color : source_color = vec4(0.075, 0.02, 0.067, 1.0);
uniform vec4 face_color : source_color = vec4(0.702, 0.949, 0.992, 1.0);
uniform vec4 maria_color : source_color = vec4(0.36, 0.55, 0.66, 1.0);
uniform vec4 crimson_color : source_color = vec4(0.69, 0.094, 0.612, 1.0);
uniform vec4 trigger_color : source_color = vec4(0.91, 0.53, 0.87, 1.0);

// TAU / PI 是内置常量，不要重定义。
const float SEAM_ANGLES[3] = { -2.18, -0.92, 0.48 };

float hash12(vec2 p)
{
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

float value_noise(vec2 p)
{
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	float a = hash12(i);
	float b = hash12(i + vec2(1.0, 0.0));
	float c = hash12(i + vec2(0.0, 1.0));
	float d = hash12(i + vec2(1.0, 1.0));
	return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

float fbm(vec2 p)
{
	float sum = 0.0;
	float amplitude = 0.5;
	for (int i = 0; i < 4; i++) {
		sum += value_noise(p) * amplitude;
		p = p * 2.03 + vec2(17.1, 9.2);
		amplitude *= 0.5;
	}
	return sum;
}

// 月海 / 环形山：只在亮面读得出来，暗面靠极低的对比保形。
vec3 SurfaceColor(vec2 sp, float rn)
{
	// 两层月海：低频给出大块暗陆，中频补碎块，边界都收得比烟雾紧。
	float sea = smoothstep(0.545, 0.610, fbm(sp * 1.35 + vec2(3.7, 1.9)));
	float maria = smoothstep(0.520, 0.585, fbm(sp * 3.10 + vec2(9.1, 2.4)));
	float craters = fbm(sp * 8.5 + vec2(11.3, 5.1));
	float pit = smoothstep(0.605, 0.680, craters);
	float rim = smoothstep(0.680, 0.735, craters) * (1.0 - smoothstep(0.735, 0.815, craters));

	vec3 lit = face_color.rgb;
	lit = mix(lit, maria_color.rgb * 0.82, sea * 0.42);
	lit = mix(lit, maria_color.rgb, maria * 0.52);
	lit = mix(lit, maria_color.rgb * 0.42, pit * 0.60);
	lit += face_color.rgb * rim * 0.26;

	// 球面感：靠月缘压暗，只在最外侧留一道亮边，避免读成平贴纸。
	lit *= mix(0.52, 1.0, smoothstep(1.0, 0.58, rn));
	lit += face_color.rgb * exp(-pow((rn - 0.955) / 0.045, 2.0)) * 0.20;
	return lit;
}

void fragment()
{
	vec2 p = (UV - 0.5) * quad_size;
	float radius = max(radius_px, 1.0);
	float r = length(p);
	float rn = r / radius;
	float angle = atan(p.y, p.x);

	float disc = 1.0 - smoothstep(radius - 0.8, radius + 0.8, r);

	// ---- 明暗分界：终止线是半轴 a = R(1-2p) 的椭圆 ----
	float a = 1.0 - 2.0 * phase;
	float yn = clamp(p.y / radius, -1.0, 1.0);
	float terminator = -a * radius * sqrt(max(0.0, 1.0 - yn * yn));
	float lit = smoothstep(terminator + 1.7, terminator - 1.7, p.x);

	// ---- 月盘 ----
	vec3 plate = plate_color.rgb * mix(0.62, 1.10, smoothstep(0.10, 1.0, rn));
	vec3 surface = SurfaceColor(p / radius, rn);
	vec3 inner = mix(plate, surface, lit);

	// 终止线暖光：暗侧贴着分界亮一圈，紫红是这张卡图的识别色，不铺满月面。
	float term_distance = exp(-pow((p.x - terminator) / (radius * 0.34), 2.0)) * (1.0 - lit);
	inner += crimson_color.rgb * term_distance * (0.34 + 0.50 * seam_glow);

	// ---- 分瓣接缝：从偏心原点发散的弧线 + 一道短同心弧 ----
	vec2 seam_origin = vec2(-0.14, 0.10) * radius;
	float seam = 0.0;
	for (int i = 0; i < 3; i++) {
		float seam_angle = SEAM_ANGLES[i];
		vec2 dir = vec2(cos(seam_angle), sin(seam_angle));
		vec2 rel = p - seam_origin;
		float along = dot(rel, dir);
		float across = abs(dot(rel, vec2(-dir.y, dir.x)));
		float curved = across + sin(clamp(along / radius, 0.0, 1.0) * 3.14159) * radius * 0.045;
		seam += smoothstep(1.15, 0.15, curved) * smoothstep(0.16, 0.30, along / radius)
			* (1.0 - smoothstep(0.88, 0.99, along / radius));
	}
	vec2 arc_rel = p - seam_origin;
	float arc_angle = atan(arc_rel.y, arc_rel.x);
	float arc = smoothstep(1.0, 0.2, abs(length(arc_rel) - radius * 0.56))
		* smoothstep(0.25, 0.55, cos(arc_angle + 1.0));
	seam += arc * 0.45;
	float seam_alpha = (0.22 + 0.42 * seam_glow) * (0.25 + 0.75 * clamp(phase, 0.0, 1.0));
	inner = mix(inner, crimson_color.rgb * 1.25, clamp(seam * seam_alpha, 0.0, 0.85));

	// ---- 月缘 ----
	float rim_line = exp(-pow((r - (radius - 0.7)) / 0.85, 2.0));
	vec3 rim_color = mix(crimson_color.rgb, face_color.rgb, lit);
	inner += rim_color * rim_line * (0.42 + 0.55 * lit + 0.75 * rim_flash);
	inner += crimson_color.rgb * exp(-pow((r - (radius + 1.6)) / 0.8, 2.0)) * (0.26 + 0.4 * rim_flash);

	// ---- 吞牌的接触线：冷青细弧 + 触点 ----
	if (contact > 0.001) {
		vec2 dir = normalize(p + vec2(0.0001));
		float angular = acos(clamp(dot(dir, contact_dir), -1.0, 1.0));
		float touch_arc = exp(-pow(angular / 0.40, 2.0))
			* exp(-pow((r - radius * 0.93) / (radius * 0.05), 2.0));
		float touch_dot = exp(-length(p - contact_dir * radius * 0.93) / 1.9);
		inner += (face_color.rgb * touch_arc * 0.85 + face_color.rgb * touch_dot * 1.1) * contact;
	}

	// ---- 外部冷光：外辉光 + 放射光芒 + 满月三重薄月缘 ----
	float halo_intensity = 0.0;
	vec3 halo_color = vec3(0.0);

	float bloom = exp(-max(r - radius, 0.0) / (radius * 0.24)) * (1.0 - disc);
	halo_intensity += bloom * (0.13 + 0.10 * face_glow);
	halo_color += face_color.rgb * bloom;

	// 光芒：细芯 + 外围柔光，长度取哈希；太均齐会读成蛛网。
	float spokes = 14.0;
	float cell = floor((angle / TAU + 0.5) * spokes);
	float cell_angle = (cell + 0.5) / spokes * TAU - 3.14159;
	float delta = abs(mod(angle - cell_angle + 3.14159, TAU) - 3.14159);
	float cell_hash = hash12(vec2(cell, 3.0));
	float length = (0.05 + 0.42 * cell_hash) * radius;
	float falloff = exp(-max(r - radius, 0.0) / max(length, 1.0));
	float core = exp(-pow(delta / (0.013 + 0.012 * cell_hash), 2.0));
	float soft = exp(-pow(delta / 0.13, 2.0)) * 0.26;
	float spike = (core + soft) * falloff * (1.0 - disc) * step(0.28, cell_hash);
	float spike_gain = (0.22 + 0.18 * face_glow) * (0.45 + 0.55 * cell_hash);
	halo_intensity += spike * spike_gain;
	halo_color += mix(face_color.rgb, trigger_color.rgb, cell_hash * 0.45) * spike;

	if (burst > 0.001) {
		for (int i = 0; i < 3; i++) {
			float step_t = clamp((burst - float(i) * 0.10) / 0.74, 0.0, 1.0);
			float ring_radius = radius * (1.12 + float(i) * 0.10)
				+ radius * 0.17 * (1.0 - pow(1.0 - step_t, 2.5));
			float ring = exp(-pow((r - ring_radius) / 0.85, 2.0)) * pow(1.0 - step_t, 2.2);
			vec3 ring_color = mix(face_color.rgb, trigger_color.rgb, clamp(float(i), 0.0, 1.0));
			halo_intensity += ring * 0.30;
			halo_color += ring_color * ring;
		}
		// 满月时额外一圈贴边辉光，让「圆满」靠光而不是靠细环成立。
		float full_bloom = exp(-max(r - radius, 0.0) / (radius * 0.16)) * burst * (1.0 - disc);
		halo_intensity += full_bloom * 0.22;
		halo_color += face_color.rgb * full_bloom;
	}

	vec3 halo = halo_intensity > 0.0001 ? halo_color / halo_intensity : vec3(0.0);
	float halo_alpha = clamp(halo_intensity, 0.0, 1.0);

	vec3 rgb = mix(halo, inner, disc);
	float alpha = max(halo_alpha, disc);
	COLOR = vec4(rgb, alpha) * COLOR;
}
