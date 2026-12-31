// Platforms: slabs, blocks or asphalt with joints, the edge stones, the wall below and the lines on top. The joints and the lines are
// calculated, so that nothing repeats and every one of them can wear.
// U is along the platform, V the distance from its edge (0 is the edge itself, and the height below it on the front), both in
// metres. The second pair is the place on the globe. Red of the corners is the zone: 0 paving, 0.5 edge stone, 1 wall. Green is 1 where
// trains stop, so that there are lines.
shader_type spatial;
#include "weathering.gdshaderinc"

instance uniform vec4 look = vec4(0.0, 0.3, 0.2, 0.5); // seed, dirt, decay, shade
instance uniform vec4 stone = vec4(0.2, 0.1, 1.0, 0.005); // length, width, pattern (0 asphalt, 1 running bond, 2 grid), joint
instance uniform vec4 tint_a : source_color = vec4(0.6);
instance uniform vec4 tint_b : source_color = vec4(0.5);
// Width of the line at the edge, distance and width of the second line, and how much of the space between is hatched (0 or 1).
instance uniform vec4 lines = vec4(0.1, 0.9, 0.12, 0.0);
// Distance and width of the ribbed strip for blind people, 0 without one.
instance uniform vec2 guide = vec2(0.0);

varying float v_away;
varying float v_height;

const float EDGE_STONE = 1.0; // m, length

void vertex() {
	v_away = lod_distance((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
}

float hash(vec2 p) {
	return textureLod(noise, (floor(p) * vec2(37.0, 17.0) + 0.5) / 512.0, 0.0).a;
}

// How much of a line of a width covers this pixel. D is the distance from its middle.
float stripe(float d, float width) {
	float soft = fwidth(d) * 0.75 + 0.002;
	return smoothstep(width * 0.5 + soft, width * 0.5 - soft, abs(d)) * min(1.0, width / soft);
}

void fragment() {
	float seed = look.x, dirt = look.y, decay = look.z;
	vec2 globe = UV2;
	vec4 wide = texture(noise, globe / 32.0);
	vec4 clouds = texture(noise, globe / 8.0);
	vec4 patches = texture(noise, globe / 2.0);
	vec4 fine = texture(noise, globe / 0.5);
	float along = UV.x, across = UV.y;
	float zone = COLOR.r;
	bool wall = zone > 0.75;
	bool edge = zone > 0.25 && !wall;
	float near = 1.0 - smoothstep(25.0, 70.0, v_away);

	Surface s;
	float joint = 0.0; // 1 in the middle of a joint
	vec2 lean = vec2(0.0);
	float each = 0.5;

	if (!edge && !wall && stone.z < 0.5) {
		s = take_varied(ASPHALT, globe / 1.6, patches.g);
		s.colour *= mix(tint_a.rgb, tint_b.rgb, clouds.r) / 0.175 * (0.8 + 0.4 * wide.r);
		// Cracks, and squares that were dug up and closed again with darker asphalt.
		float crack = smoothstep(0.955, 0.985, texture(noise, globe / 4.0 + 0.03 * fine.rg).b) * smoothstep(0.2, 0.7, decay + 0.5 * (clouds.g - 0.5));
		vec2 cell = vec2(along / 3.7 + seed * 5.0, across / 1.9);
		vec2 inside = abs(fract(cell) - 0.5);
		float patched = step(hash(cell + 3.0), 0.28 * decay) * step(max(inside.x, inside.y), 0.36);
		s.colour = mix(s.colour, vec3(0.055) * (0.8 + 0.5 * fine.r), 0.8 * patched);
		joint = crack;
	} else {
		vec2 size = edge ? vec2(EDGE_STONE, 10.0) : (wall ? vec2(2.0, 10.0) : stone.xy);
		vec2 p = vec2(along, edge || wall ? 5.0 : across) / size;
		if (!edge && !wall && stone.z < 1.5) p.x += 0.5 * mod(floor(p.y), 2.0);
		vec2 id = floor(p);
		vec2 f = (fract(p) - 0.5) * size; // metres from the middle of the stone
		vec2 gap = size * 0.5 - abs(f);   // metres to the joints
		float width = edge || wall ? 0.008 : stone.w;
		float nearest = min(gap.x, gap.y);
		float soft = fwidth(along) + fwidth(across);
		joint = (1.0 - smoothstep(width * 0.5, width * 0.5 + 0.004 + soft, nearest)) * min(1.0, 2.0 * width / max(soft, 0.0001));
		float a = hash(id + 11.0 + seed * 50.0), b = hash(id.yx * 1.3 + 5.0);
		each = a;
		s = take(CONCRETE, globe / 1.6 + vec2(a, b) * 3.0);
		// Large faces were cast against boards and show little of the texture.
		if (wall) s = Surface(mix(vec3(0.475), s.colour, 0.45), s.slope * 0.35, s.roughness, 0.0);
		vec3 tint = edge || wall ? mix(vec3(0.21, 0.2, 0.175), vec3(0.29, 0.28, 0.255), a) : mix(tint_a.rgb, tint_b.rgb, smoothstep(0.25, 0.75, 0.65 * a + 0.35 * clouds.r));
		s.colour *= tint / 0.475 * (0.86 + 0.28 * b);
		// A spot where the stones were taken up, and newer ones put in.
		if (!edge && !wall) s.colour = mix(s.colour, s.colour * 1.22 + 0.01, step(0.93 - 0.12 * decay, texture(noise, id * size / 32.0 + seed).g));
		// Rounded edges, and none lies quite level.
		vec2 bevel = -sign(f) * (1.0 - smoothstep(0.0, 0.012, gap - width * 0.5)) * 0.7;
		lean = bevel * near + (vec2(a, b) - 0.5) * 0.05 * (0.3 + decay);
		s.slope = s.slope * 0.7 + lean;
		s.roughness = 0.85;
		// Corners break off.
		float broken = smoothstep(0.03, 0.0, gap.x + gap.y - 0.05 * fine.g) * step(0.75 - 0.4 * decay, b);
		joint = max(joint, broken * (edge ? 1.0 : 0.5));
	}

	// ---- Steps wear a lighter, smoother path along the second line
	if (!edge && !wall) {
		float walked = exp(-pow((across - 1.7) / 0.8, 2.0)) * (0.4 + 0.6 * clouds.r);
		s.colour *= 1.0 + 0.16 * walked;
		s.roughness -= 0.12 * walked;
		// Chewing gum.
		vec2 gum = globe * 3.0;
		vec2 middle = vec2(hash(gum), hash(gum.yx + 9.0)) * 0.7 + 0.15;
		float spot = (1.0 - smoothstep(0.045, 0.06, length((fract(gum) - middle) * vec2(1.0, 1.3)))) * step(0.86 - 0.12 * walked, hash(gum + 31.0));
		cover(s, vec3(0.05, 0.048, 0.045), 0.8, 0.65 * spot * near);
	}

	// ---- Paint
	float worn = 0.55 * patches.g + 0.3 * fine.r + 0.15 * clouds.g; // where the paint goes first
	float keeps = 1.0 - smoothstep(0.98 - 0.52 * decay - 0.08, 0.98 - 0.52 * decay + 0.06, worn + 0.12 * joint);
	if (!wall && COLOR.g > 0.98) {
		float line = 0.0;
		// At the very edge, on top and a little over the rounding.
		if (lines.x > 0.0) line = stripe(across - lines.x * 0.5, lines.x);
		if (lines.z > 0.0) line = max(line, stripe(across - lines.y - lines.z * 0.5, lines.z));
		if (lines.w > 0.5 && across > lines.x && across < lines.y) line = max(line, stripe(mod(along + across * 0.6, 1.25) - 0.6, 0.3));
		vec3 white = vec3(0.72, 0.71, 0.67) * (0.85 + 0.2 * fine.r);
		s.colour = mix(s.colour, white, line * keeps);
		s.roughness = mix(s.roughness, 0.55, line * keeps);
		s.slope *= 1.0 - 0.5 * line * keeps;
	}
	if (guide.y > 0.0 && COLOR.g > 0.98 && !edge && !wall) {
		float on = stripe(across - guide.x - guide.y * 0.5, guide.y);
		float rib = cos((across - guide.x) / 0.03 * PI);
		s.colour = mix(s.colour, vec3(0.62, 0.61, 0.57) * (0.9 + 0.1 * rib) * (0.85 + 0.25 * hash(vec2(along / 0.3, 3.0))), on);
		s.slope.y += on * near * 0.6 * sin((across - guide.x) / 0.03 * PI);
	}

	// ---- Dirt
	float gather = wall ? 0.0 : exp(-across / 0.5) * 0.3;
	float grime = dirt * (0.2 + 0.55 * clouds.g * patches.r + gather + 0.35 * smoothstep(0.6, 0.95, clouds.b));
	cover(s, SOOT * 1.5 * (0.7 + 0.8 * fine.r), 0.9, clamp(grime, 0.0, 0.75));
	if (wall || edge) {
		// Water runs from the joints over the front, dust comes from the brakes.
		float down = wall ? across : 0.0;
		float threads = texture(noise, vec2(along * 1.3, down * 0.12 + seed)).g * 0.6 + texture(noise, vec2(along * 5.0, down * 0.3)).r * 0.4;
		float run = smoothstep(0.62 - 0.35 * dirt, 1.0, threads) * (wall ? 1.0 : 0.25);
		cover(s, SOOT * 1.3, 0.95, clamp(run * (0.45 + 0.7 * dirt), 0.0, 0.85));
		if (wall) cover(s, BRAKE_DUST * 0.8, 0.95, clamp((0.3 + 0.6 * dirt) * smoothstep(0.1, 0.9, down) * (0.5 + 0.7 * patches.r), 0.0, 0.8));
	}

	// ---- Joints with sand, moss and weeds
	float green = smoothstep(0.75 - 0.6 * dirt, 1.05 - 0.45 * dirt, 0.6 * clouds.g + 0.5 * patches.r);
	vec3 filled = mix(vec3(0.07, 0.06, 0.048), MOSS * 1.5 * (0.6 + 0.9 * fine.r), green);
	s.colour = mix(s.colour, filled, 0.9 * joint);
	s.roughness = mix(s.roughness, 1.0, joint);
	float spread = green * dirt * smoothstep(0.55, 0.9, fine.g * 0.6 + patches.g * 0.5) * (wall ? 0.5 + 0.8 * smoothstep(0.3, 0.8, across) : (edge ? 0.8 : 0.55));
	cover(s, MOSS * (0.6 + 0.9 * fine.r), 1.0, clamp(spread, 0.0, 0.85));

	ALBEDO = s.colour * (0.95 + 0.1 * look.w);
#ifdef GLOSS
	// Where people walk the stone is polished, and between the stones it is not.
	float trodden = edge || wall ? 0.0 : exp(-pow((across - 1.7) / 1.1, 2.0));
	ROUGHNESS = clamp(mix(s.roughness * mix(1.15, 0.8, clouds.g * trodden + 0.4 * wide.r), 1.0, joint), 0.25, 1.0);
	SPECULAR = 0.45;
#else
	ROUGHNESS = clamp(s.roughness, 0.3, 1.0);
	SPECULAR = 0.35;
#endif
	AO = 1.0 - 0.6 * joint;
#ifdef RELIEF
	NORMAL = bend(NORMAL, VERTEX, UV, s.slope * 1.5 * (1.0 - smoothstep(50.0, 160.0, v_away)));
#else
	NORMAL = bend(NORMAL, VERTEX, UV, s.slope * near);
#endif
}
