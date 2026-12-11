shader_type canvas_item;

// 遗忘形态的月轮：分瓣圆盘 + 月面质感（月海 / 环形山）+ 软终止线 + 月缘与冷光。
// 观感语义见 docs/oblivion-form-vfx-design.md；层结构与参数口径见 docs/mechanic-authoring.md 12.6。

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

// 秒：只用于光束的缓慢起伏与拉丝，不做整月旋转。
instance uniform float time = 0.0;

// 画布边长（px）；月轮直径取其中约 47%，其余留给光晕与三重月缘。
uniform vec2 quad_size = vec2(150.0, 150.0);
uniform float radius_px = 35.0;

uniform vec4 plate_color : source_color = vec4(0.043, 0.071, 0.188, 1.0);
uniform vec4 face_color : source_color = vec4(0.702, 0.949, 0.992, 1.0);
uniform vec4 maria_color : source_color = vec4(0.36, 0.55, 0.66, 1.0);
uniform vec4 crimson_color : source_color = vec4(0.69, 0.094, 0.612, 1.0);
uniform vec4 trigger_color : source_color = vec4(0.91, 0.53, 0.87, 1.0);

// TAU / PI 是内置常量，不要重定义。
const float SEAM_ANGLES[3] = { -2.18, -0.92, 0.48 };
// 暗面星点位置（以月轮半径为单位）：只落在左侧暗面，不与终止线抢读。
const vec2 STAR_POS[4] = { vec2(-0.42, -0.38), vec2(-0.18, 0.46), vec2(-0.66, 0.10), vec2(-0.34, -0.70) };
// 三道主光都朝亮面一侧（左）洒出：写死而不是按格子取哈希，只有三格时哈希会把某一道随机抽掉。
const float BEAM_ANGLES[3] = { -2.60, 3.00, 2.30 };
const float BEAM_LENGTHS[3] = { 1.10, 0.78, 0.56 };
const float BEAM_WIDTHS[3] = { 0.085, 0.070, 0.058 };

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
	// 两层月海：低频给出大块暗陆，中频补碎块；环形山宁少不密，密了读成脏点。
	float sea = smoothstep(0.520, 0.575, fbm(sp * 1.05 + vec2(3.7, 1.9)));
	float maria = smoothstep(0.545, 0.610, fbm(sp * 2.40 + vec2(9.1, 2.4)));
	float craters = fbm(sp * 5.2 + vec2(11.3, 5.1));
	float pit = smoothstep(0.660, 0.730, craters);
	float rim = smoothstep(0.730, 0.775, craters) * (1.0 - smoothstep(0.775, 0.845, craters));

	vec3 lit = face_color.rgb;
	lit = mix(lit, maria_color.rgb * 0.72, sea * 0.58);
	lit = mix(lit, maria_color.rgb, maria * 0.46);
	lit = mix(lit, maria_color.rgb * 0.46, pit * 0.42);
	lit += face_color.rgb * rim * 0.22;

	// 球面感：靠月缘压暗，只在最外侧留一道亮边，避免读成平贴纸。
	lit *= mix(0.50, 1.06, 1.0 - smoothstep(0.58, 1.0, rn));
	lit += face_color.rgb * exp(-pow((rn - 0.955) / 0.045, 2.0)) * 0.26;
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
	float lit = 1.0 - smoothstep(terminator - 1.7, terminator + 1.7, p.x);

	// ---- 月盘 ----
	vec3 plate = plate_color.rgb * mix(0.62, 1.10, smoothstep(0.10, 1.0, rn));
	// 暗面星点：朔月时月轮仍是一块可辨的深蓝盘，而不是一个黑洞。
	float stars = 0.0;
	for (int i = 0; i < 4; i++) {
		float sd = length(p / radius - STAR_POS[i]);
		stars += exp(-pow(sd / 0.036, 2.0)) * (0.60 + 0.40 * sin(time * 1.3 + float(i) * 2.1));
	}
	plate += face_color.rgb * stars * 0.42;
	vec3 surface = SurfaceColor(p / radius, rn);
	vec3 inner = mix(plate, surface, lit);

	// 终止线暖光：暗侧贴着分界亮一圈，紫红是这张卡图的识别色，不铺满月面。
	float term_distance = exp(-pow((p.x - terminator) / (radius * 0.20), 2.0)) * (1.0 - lit);
	inner += crimson_color.rgb * term_distance * (0.34 + 0.45 * seam_glow);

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
		seam += (1.0 - smoothstep(0.15, 1.15, curved)) * smoothstep(0.16, 0.30, along / radius)
			* (1.0 - smoothstep(0.88, 0.99, along / radius));
	}
	vec2 arc_rel = p - seam_origin;
	float arc_angle = atan(arc_rel.y, arc_rel.x);
	float arc = (1.0 - smoothstep(0.2, 1.0, abs(length(arc_rel) - radius * 0.56)))
		* smoothstep(0.25, 0.55, cos(arc_angle + 1.0));
	seam += arc * 0.45;
	float seam_alpha = (0.22 + 0.42 * seam_glow) * (0.25 + 0.75 * clamp(phase, 0.0, 1.0));
	inner = mix(inner, crimson_color.rgb * 1.25, clamp(seam * seam_alpha, 0.0, 0.85));

	// ---- 月缘 ----
	float rim_line = exp(-pow((r - (radius - 0.7)) / 0.85, 2.0));
	vec3 rim_color = mix(crimson_color.rgb, face_color.rgb, lit);
	inner += rim_color * rim_line * (0.42 + 0.55 * lit + 0.75 * rim_flash);
	inner += crimson_color.rgb * exp(-pow((r - (radius + 1.6)) / 0.8, 2.0)) * (0.26 + 0.4 * rim_flash);

	// ---- 吞牌的接触线：冷青细弧 + 近白触点 ----
	// 接触点常落在亮面上，冷青压不出对比，因此弧线取冷青到触发的浅紫、触点用近白。
	if (contact > 0.001) {
		vec2 dir = normalize(p + vec2(0.0001));
		float angular = acos(clamp(dot(dir, contact_dir), -1.0, 1.0));
		float touch_arc = exp(-pow(angular / 0.40, 2.0))
			* exp(-pow((r - radius * 0.93) / (radius * 0.05), 2.0));
		float touch_dot = exp(-length(p - contact_dir * radius * 0.93) / 1.9);
		vec3 touch_color = mix(face_color.rgb * 1.15, trigger_color.rgb, 0.45);
		inner += (touch_color * touch_arc * 0.95 + vec3(1.0, 0.99, 1.0) * touch_dot * 1.25) * contact;
	}

	// ---- 外部月光：贴边日冕 + 双色辉光 + 楔形光束 + 满月拉丝 ----
	float halo_intensity = 0.0;
	vec3 halo_color = vec3(0.0);
	float outside = max(r - radius, 0.0);

	// 日冕：贴着月缘的一道亮环，让轮廓「在发光」而不是「被描了边」。
	float corona = exp(-outside / (radius * 0.055)) * (1.0 - disc);
	halo_intensity += corona * (0.20 + 0.12 * face_glow);
	halo_color += face_color.rgb * corona;

	// 宽辉光：近处冷青、远处偏触发浅紫，读成月光而不是一团白雾。
	float bloom = exp(-outside / (radius * 0.34)) * (1.0 - disc);
	vec3 bloom_color = mix(face_color.rgb, trigger_color.rgb,
		smoothstep(0.0, radius * 1.5, outside));
	halo_intensity += bloom * (0.085 + 0.055 * face_glow);
	halo_color += bloom_color * bloom;

	// 三道长度不等的主光：九道等距楔形会把月轮读成「带刺的星」。
	float beam = 0.0;
	for (int i = 0; i < 3; i++) {
		float delta = abs(mod(angle - BEAM_ANGLES[i] + PI, TAU) - PI);
		float beam_width = BEAM_WIDTHS[i] + 0.05 * (outside / radius);
		float beam_core = exp(-pow(delta / (beam_width * 0.42), 2.0));
		beam += (exp(-pow(delta / beam_width, 2.0)) + beam_core * 0.65)
			* exp(-outside / (BEAM_LENGTHS[i] * radius))
			* (0.80 + 0.20 * sin(time * 0.85 + float(i) * 2.1));
	}
	beam *= (1.0 - disc);
	halo_intensity += beam * (0.14 + 0.12 * face_glow);
	vec3 beam_color = mix(face_color.rgb, trigger_color.rgb, 0.20 + 0.45 * smoothstep(0.0, radius * 1.5, outside));
	halo_color += beam_color * beam;

	// 满月峰值的一线横向拉丝：只在触发窗口出现，常驻时不抢戏。
	float streak = exp(-pow(p.y / (radius * 0.055), 2.0)) * exp(-abs(p.x) / (radius * 1.7)) * burst;
	halo_intensity += streak * 0.20;
	halo_color += face_color.rgb * streak;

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

	// 画布边缘淡出：光晕吃到方形画布边界会露出一条硬直边。
	float edge_fade = 1.0 - smoothstep(0.34, 0.495, max(abs(UV.x - 0.5), abs(UV.y - 0.5)));
	halo_intensity *= edge_fade;

	vec3 halo = halo_intensity > 0.0001 ? halo_color / halo_intensity : vec3(0.0);
	float halo_alpha = clamp(halo_intensity, 0.0, 1.0);

	vec3 rgb = mix(halo, inner, disc);
	float alpha = max(halo_alpha, disc);
	COLOR = vec4(rgb, alpha) * COLOR;
}
