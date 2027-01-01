// Dirt and wear on the vehicles of a train, the last step of vehicle.gdshaderinc. It knows nothing about the model but
// where a place is on the vehicle and which way it looks: dust from the wheels lies low on the walls, soot on the roof, insects stick to
// the ends, shoes leave prints on the floor. How much of everything there is was thrown when the vehicle appeared (VehicleWear.cs).
// The sizes and colours are estimates after photos.

// Red are clouds, green patches, blue cracks and alpha grain. Every value is equally common.
uniform sampler2D wear_noise : repeat_enable, filter_linear_mipmap;

// From the mesh to the vehicle at rest: X to the right, Y above the rails, Z from the middle to the rear. Dirt stays on what moves.
instance uniform vec4 wear_x : instance_index(0) = vec4(1.0, 0.0, 0.0, 0.0);
instance uniform vec4 wear_y : instance_index(1) = vec4(0.0, 1.0, 0.0, 0.0);
instance uniform vec4 wear_z : instance_index(2) = vec4(0.0, 0.0, 1.0, 0.0);
// Half the length over the buffers, half the distance of the bogies, lower and upper edge of the walls.
instance uniform vec4 wear_form : instance_index(3) = vec4(9.5, 4.75, 1.3, 3.5);
// Half the width, the floor, 1 for parts of a cab, the seed.
instance uniform vec4 wear_more : instance_index(4) = vec4(1.4, 1.25, 0.0, 0.0);
// Sides, frame, roof, ends.
instance uniform vec4 wear_dirt : instance_index(5) = vec4(0.0);
// Glass, scratches, floor, buffers.
instance uniform vec4 wear_marks : instance_index(6) = vec4(0.0);

#ifdef UNEVEN
// Metres that the sheet is bent between two posts, and that a dent is deep (SheetMetal.cs).
instance uniform vec4 wear_metal : instance_index(7) = vec4(0.0);
#endif

varying vec3 wear_place;
varying vec3 wear_normal;

const vec3 WEAR_DUST = vec3(0.150, 0.118, 0.085), WEAR_BRAKE = vec3(0.085, 0.046, 0.027), WEAR_SOOT = vec3(0.032, 0.029, 0.026);
const vec3 WEAR_OIL = vec3(0.012, 0.010, 0.008), WEAR_RUST = vec3(0.150, 0.056, 0.020), WEAR_STEEL = vec3(0.300, 0.295, 0.280);

// For the vertices, which have to write this into wear_place (with 1) and wear_normal (with 0).
vec3 wear_on_vehicle(vec4 v) {
	return vec3(dot(wear_x, v), dot(wear_y, v), dot(wear_z, v));
}

vec4 wear_hash(vec2 p) {
	vec4 q = fract(vec4(p.xyxy) * vec4(0.1031, 0.1030, 0.0973, 0.1099));
	q += dot(q, q.wzxy + 33.33);
	return fract((q.xxyz + q.yzzw) * q.zywx);
}

#ifdef UNEVEN
// The slope of the sides of an old body, along X, Y and Z of the vehicle. Only the light shows it: the outline stays as it is, because
// nobody can see a few millimetres there.
vec3 uneven_metal() {
	vec3 p = wear_place, n = normalize(wear_normal);
	float low = wear_form.z, top = wear_form.w, seed = wear_more.w;
	// Only walls, and only while a field is much larger than a pixel: otherwise it would glitter.
	float there = smoothstep(0.75, 0.95, abs(n.x)) * smoothstep(low, low + 0.15, p.y) * (1.0 - smoothstep(top - 0.15, top, p.y));
	there *= 1.0 - smoothstep(0.03, 0.12, length(fwidth(p)));
	if (there <= 0.0) return vec3(0.0);
	vec2 side = vec2(floor(seed * 4096.0), sign(n.x) * 7.0);
	vec2 slope = vec2(0.0);

	// Between the posts of the frame, which the heat of welding has pulled in: each field is bent in or out by its own amount.
	const float WIDTH = 0.85;
	float tall = (top - low) * 0.5;
	vec2 at = vec2(p.z / WIDTH, (p.y - low) / tall);
	vec4 h = wear_hash(floor(at) + side);
	vec2 s = sin(PI * at);
	slope += wear_metal.x * (h.x * 1.6 - 1.1) * PI * vec2(sin(TAU * at.x) * s.y * s.y / WIDTH, s.x * s.x * sin(TAU * at.y) / tall);

	// Where something has once pushed against it.
	const float CELL = 1.5;
	vec2 q = p.zy / CELL;
	vec4 k = wear_hash(floor(q) + side + 31.0), m = wear_hash(floor(q) + side + 77.0);
	if (k.x < 0.45) {
		float r = mix(0.18, 0.42, k.w);
		vec2 away = (fract(q) - 0.5 - (k.yz - 0.5) * 0.45) * CELL / (r * vec2(mix(0.8, 1.3, m.x), 1.0));
		slope += wear_metal.y * mix(0.3, 1.0, m.y) * 4.0 * max(1.0 - dot(away, away), 0.0) * away / r;
	}
	// Paint here mirrors only the sky and a plain ground, and not the trees and edges that show a bent sheet best. So it is bent more
	// than it really is.
	const float SHOWN = 3.0;
	return vec3(0.0, slope.yx) * there * SHOWN;
}
#endif

struct WearSurface {
	vec3 colour;
	float roughness;
	float metallic;
	float alpha;
};

void wear_cover(inout WearSurface s, vec3 colour, float roughness, float amount) {
	amount = clamp(amount, 0.0, 1.0);
	s.colour = mix(s.colour, colour, amount);
	s.roughness = mix(s.roughness, roughness, amount);
	s.metallic *= 1.0 - amount;
	s.alpha = max(s.alpha, mix(s.alpha, 1.0, amount));
}

// How much of a pixel lies on a scratch. In some of the cells of a grid there is one, mostly along the vehicle.
float wear_scratch(vec2 q, float cell, float chance, float width, float slant, float pixel) {
	vec2 id = floor(q / cell);
	vec4 h = wear_hash(id + 17.0);
	if (h.x > chance) return 0.0;
	vec4 k = wear_hash(id + 91.0);
	vec2 at = (fract(q / cell) - 0.5 - (h.yz - 0.5) * 0.4) * cell;
	float angle = (h.w - 0.5) * 2.0 * slant;
	vec2 along = vec2(cos(angle), sin(angle));
	float x = dot(at, along), reach = cell * mix(0.08, 0.28, k.x);
	// Slightly bent, and thin at the ends.
	float y = dot(at, vec2(-along.y, along.x)) + (k.y - 0.5) * x * x / cell;
	float w = width * mix(0.5, 1.6, k.z) * clamp((reach - abs(x)) / (reach * 0.5), 0.0, 1.0);
	float broken = smoothstep(0.12, 0.4, texture(wear_noise, vec2(x * 3.0, k.w)).g);
	return clamp((w - abs(y)) / pixel + 0.5, 0.0, 1.0) * min(1.0, w / pixel) * broken;
}

// Insects: small splashes, drawn upwards by the wind.
float wear_insects(vec2 q, float amount, float pixel) {
	float sum = 0.0;
	for (int i = 0; i < 2; i++) {
		float cell = i == 0 ? 0.075 : 0.19;
		vec2 p = q + float(i) * 3.7, id = floor(p / cell);
		vec4 h = wear_hash(id + 5.0);
		if (h.x > amount * (i == 0 ? 0.5 : 0.35)) continue;
		vec2 at = (fract(p / cell) - 0.5 - (h.yz - 0.5) * 0.5) * cell;
		at.y *= at.y > 0.0 ? 0.45 : 1.0;
		float r = (i == 0 ? 0.0022 : 0.0048) * mix(0.4, 1.5, h.w * h.w);
		float ragged = texture(wear_noise, q / 0.05).a;
		sum += clamp((r * (0.55 + 0.9 * ragged) - length(at)) / pixel + 0.5, 0.0, 1.0) * min(1.0, r / pixel);
	}
	return min(sum, 1.0);
}

// The prints of shoes on the floor, each a sole and a heel.
float wear_prints(vec2 q, float amount) {
	float sum = 0.0;
	for (int i = 0; i < 2; i++) {
		vec2 p = q + float(i) * vec2(0.23, 0.31), id = floor(p / 0.46);
		vec4 h = wear_hash(id + float(i) * 57.0);
		if (h.x > amount) continue;
		vec2 at = (fract(p / 0.46) - 0.5 - (h.yz - 0.5) * 0.25) * 0.46;
		float angle = h.w * 6.283, c = cos(angle), s = sin(angle);
		at = vec2(c * at.x - s * at.y, s * at.x + c * at.y);
		float sole = length(vec2(at.x / 0.046, (at.y - 0.045) / 0.085)), heel = length(vec2(at.x / 0.034, (at.y + 0.095) / 0.036));
		float profile = 0.6 + 0.4 * step(0.35, fract(at.y / 0.014 + 0.6 * abs(at.x) / 0.014));
		sum = max(sum, (1.0 - smoothstep(0.80, 1.0, min(sole, heel))) * profile * mix(0.4, 1.0, h.y));
	}
	return sum * smoothstep(0.05, 0.6, texture(wear_noise, q / 0.17).g);
}

// Two buffers rub each other bright and leave grease between them, never in the same place. `at` counts from the middle of the face.
void wear_buffer(inout WearSurface s, vec2 at, vec2 which, float amount, vec4 fine, float pixel) {
	vec4 h = wear_hash(which), k = wear_hash(which + 43.0);
	vec4 big = texture(wear_noise, at / 1.6 + h.xy), mid = texture(wear_noise, at / 0.55 + k.xy);
	// Bright steel, with scratches from curves: across and slightly bowed
	float rough_edge = 0.05 * (big.g - 0.5) + 0.02 * (mid.g - 0.5);
	float bright = (1.0 - smoothstep(0.10, 0.16, abs(at.y) + rough_edge)) * (1.0 - smoothstep(0.17, 0.25, abs(at.x) + rough_edge)) * smoothstep(0.0, 0.35, amount);
	float drawn = texture(wear_noise, vec2(at.x / 0.9 + h.z, (at.y + (k.z - 0.5) * at.x * at.x) / 0.035)).g;
	float before = 1.0 - bright;
	s.colour = mix(s.colour, WEAR_STEEL * (0.62 + 0.55 * drawn) * (0.8 + 0.4 * big.r), bright);
	s.roughness = mix(s.roughness, 0.38 + 0.22 * mid.g, bright);
	s.metallic = mix(s.metallic, 0.55, bright);
	wear_cover(s, WEAR_RUST * 0.7, 0.9, before * amount * 0.7 * smoothstep(0.35, 0.8, mid.g * 0.6 + big.r * 0.5));
	// Grease: a blot, wiped to one side, with the ring that the other buffer has pressed into it
	vec2 centre = (h.zw - 0.5) * vec2(0.13, 0.09);
	vec2 p = at - centre;
	float turn = k.w * 6.283;
	vec2 wipe = vec2(cos(turn), sin(turn) * 0.6);
	float pulled = dot(p, wipe);
	p -= wipe * max(pulled, 0.0) * mix(0.1, 0.55, k.x);
	float size = mix(0.035, 0.155, clamp(amount * mix(0.55, 1.25, h.x), 0.0, 1.0));
	float r = length(p * vec2(0.85, 1.1)) + 0.060 * (big.r - 0.5) * smoothstep(0.0, 0.1, size) + 0.022 * (mid.r - 0.5) + 0.004 * (fine.g - 0.5);
	float grease = 1.0 - smoothstep(size - 0.004, size + 0.007, r);
	float thin = (1.0 - smoothstep(size, size * 1.7, r)) * 0.55 * mid.g;
	float ring = exp(-pow((r - size * mix(0.35, 0.65, k.y)) / 0.004, 2.0)) * smoothstep(0.35, 0.65, mid.r);
	float bare = 1.0 - smoothstep(0.010, 0.022, r + 0.02 * (mid.a - 0.4));
	// Flung away in drops
	vec2 cell = floor((at + 0.5) / 0.034);
	vec4 d = wear_hash(cell + which * 3.0);
	float drop = d.x < amount * 0.20 ? 1.0 - smoothstep(0.0, 1.5 * pixel + 0.001, length((fract((at + 0.5) / 0.034) - 0.5 - (d.yz - 0.5) * 0.5) * 0.034) - 0.007 * d.w) : 0.0;
	wear_cover(s, WEAR_OIL + 0.10 * ring + 0.16 * bare * step(0.4, k.z), mix(0.30, 0.55, mid.g), max(max(grease, thin), drop) * smoothstep(0.02, 0.15, amount));
}

void wear(inout vec3 colour, inout float roughness, inout float metallic, inout float alpha) {
	WearSurface s = WearSurface(colour, roughness, metallic, alpha);
	vec3 p = wear_place, n = normalize(wear_normal);
	float pixel = max(length(fwidth(p)) * 0.7, 0.0001);
	float half_length = wear_form.x, bogie = wear_form.y, low = wear_form.z, top = wear_form.w;
	float half_width = wear_more.x, floor_level = wear_more.y, seed = wear_more.w;
	float sides = wear_dirt.x, frame = wear_dirt.y, roof = wear_dirt.z, ends = wear_dirt.w;
	float glass = wear_marks.x, scratches = wear_marks.y, soles = wear_marks.z, buffers = wear_marks.w;

	// Metres on the surface, from the side that it looks at the most. Another place in the noise for every vehicle and side.
	vec3 a = abs(n);
	vec2 q = a.x >= a.y && a.x >= a.z ? p.zy : a.z >= a.y ? p.xy : p.xz;
	vec2 shift = floor(vec2(seed * 97.0, seed * 1013.0)) + (a.x >= a.y && a.x >= a.z ? sign(n.x) * vec2(11.3, 0.4) : a.z >= a.y ? sign(n.z) * vec2(5.7, 0.8) : vec2(0.0));
	vec2 at = q + shift * 1.37;
	float clouds = texture(wear_noise, at / 5.3).r;
	vec4 middle = texture(wear_noise, at / 1.1 + 0.31);
	vec4 fine = texture(wear_noise, at / 0.24);

	// Inside is what belongs to a cab, and what looks towards the middle of the vehicle.
	bool within = abs(p.x) < half_width - 0.05 && p.y > floor_level - 0.05 && p.y < top - 0.05 && abs(p.z) < half_length - 0.4;
	bool inwards = n.x * sign(p.x) < 0.3 && n.z * sign(p.z) < 0.3;
	bool inside = wear_more.z > 0.5 || (within && inwards);
	float forwards = max(n.z * sign(p.z), 0.0) * smoothstep(half_length - 3.2, half_length - 1.6, abs(p.z));

#ifdef HAS_ALPHA
	const bool pane = true;
#else
	const bool pane = false;
#endif
	if (pane) {
		// Dust, washed down in lines by the rain
		float lines = texture(wear_noise, vec2(at.x / 0.45, at.y / 7.0)).g;
		float film = glass * (0.03 + 0.15 * clouds * clouds + 0.10 * smoothstep(0.45, 0.95, lines) + 0.05 * fine.a);
		wear_cover(s, vec3(0.30, 0.275, 0.24), 0.85, film);
		wear_cover(s, vec3(0.36, 0.32, 0.22) * (0.25 + 1.0 * fine.g), 0.8, 0.8 * wear_insects(at, ends * forwards, pixel));
		float line = wear_scratch(at, 0.85, scratches * 0.45, 0.0010, 1.3, pixel) + 0.5 * wear_scratch(at + 0.4, 0.38, scratches * 0.35, 0.0005, 1.5, pixel);
		wear_cover(s, vec3(0.85), 0.5, 0.75 * min(line, 1.0));
	} else if (inside) {
		float level = smoothstep(0.75, 0.95, n.y);
		float on_floor = level * (1.0 - smoothstep(0.03, 0.08, abs(p.y - floor_level)));
		// The floor: a grey film with trodden patches, prints of shoes, sand and small stones
		float film = soles * (0.15 + 0.65 * smoothstep(0.25, 0.95, 0.6 * clouds + 0.5 * middle.g));
		wear_cover(s, WEAR_DUST * 0.75, 0.92, on_floor * film);
		wear_cover(s, WEAR_DUST * mix(0.30, 1.9, step(0.4, fract(seed * 7.0))), 0.95, on_floor * smoothstep(0.0, 0.5, soles) * 0.8 * wear_prints(at, 0.10 + 0.38 * soles));
		vec4 grit = wear_hash(floor(at / 0.021));
		float stone = length((fract(at / 0.021) - 0.5 - (grit.yz - 0.5) * 0.6) * 0.021) - 0.0028 * grit.w;
		wear_cover(s, WEAR_DUST * mix(0.3, 1.6, grit.y), 0.95, on_floor * step(grit.x, soles * 0.16 * smoothstep(0.3, 0.9, middle.r)) * clamp(0.5 - stone / pixel, 0.0, 1.0));
		// Shoes scuff what stands on the floor
		float above = p.y - floor_level;
		wear_cover(s, WEAR_SOOT, 0.8, (1.0 - level) * soles * 0.55 * (1.0 - smoothstep(0.02, 0.32, above)) * smoothstep(0.55, 0.95, texture(wear_noise, vec2(at.x / 0.5, at.y / 0.09)).g));
		// Dust on everything that lies flat, and small scratches
		wear_cover(s, vec3(0.24, 0.225, 0.20), 0.95, level * (1.0 - on_floor) * soles * (0.03 + 0.14 * clouds * middle.g));
		float line = wear_scratch(at, 0.21, scratches * 0.35, 0.0004, 1.5, pixel);
		s.colour = mix(s.colour, s.colour * 0.6 + 0.16, 0.5 * line);
	} else {
		float wall = smoothstep(low - 0.10, low + 0.02, p.y);
		float roofs = smoothstep(top - 0.06, top + 0.10, p.y) * smoothstep(0.25, 0.75, n.y);
		float height = max(p.y - low, 0.0);
		// Steel that is always rubbed, like the tread of a wheel, stays bright.
		float hold = 1.0 - 0.75 * smoothstep(0.5, 0.9, metallic);

		// The walls: dust from the wheels, thick at the bottom and beside the bogies
		float spray = exp(-pow((abs(p.z) - bogie) / 1.9, 2.0));
		float dust = sides * (0.06 + 0.20 * clouds + (0.60 + 0.60 * spray) * exp(-height / (0.45 + 0.45 * clouds)) * (0.45 + 0.75 * middle.g));
		wear_cover(s, mix(WEAR_DUST, WEAR_BRAKE, 0.25 + 0.35 * spray), 0.88, wall * dust * (1.0 - roofs));
		// What the rain washes down from the roof
		float wide = texture(wear_noise, vec2(at.x / 1.9, at.y / 26.0)).g, thin = texture(wear_noise, vec2(at.x / 0.42, at.y / 19.0 + 0.4)).r;
		float fall = wall * a.x * smoothstep(low + 0.1, top, p.y + 0.9 * (wide - 0.5));
		float streaks = 0.5 * smoothstep(0.80 - 0.35 * sides, 1.05, wide) + 0.65 * smoothstep(0.86 - 0.30 * sides, 1.0, thin);
		wear_cover(s, mix(WEAR_SOOT, WEAR_BRAKE, 0.5), 0.85, sides * 0.75 * fall * streaks);
		// The ends: dirt from below, and insects where the wind hits
		wear_cover(s, mix(WEAR_DUST, WEAR_SOOT, 0.35), 0.88, wall * forwards * ends * (0.02 + 0.09 * clouds * middle.r + 0.50 * exp(-height / 0.45) * middle.g));
		wear_cover(s, vec3(0.26, 0.22, 0.13) * (0.35 + fine.g), 0.8, wall * 0.85 * wear_insects(at, ends * forwards * (0.4 + 0.6 * exp(-abs(height - 0.7))), pixel));

		// The roof: soot and the dust of the contact strips
		wear_cover(s, mix(WEAR_SOOT, WEAR_BRAKE, 0.30 + 0.3 * middle.r), 0.92, roofs * roof * (0.22 + 0.45 * clouds + 0.30 * middle.g));

		// The frame and the running gear: brown from the brakes, and oil
		float under = (1.0 - wall) * hold;
		wear_cover(s, mix(WEAR_BRAKE, WEAR_DUST, 0.25 + 0.5 * clouds), 0.92, under * frame * (0.22 + 0.42 * clouds + 0.32 * middle.g + 0.25 * max(n.y, 0.0)));
		wear_cover(s, WEAR_OIL, 0.35, under * smoothstep(1.02 - 0.24 * frame, 1.06 - 0.12 * frame, 0.72 * middle.r + 0.36 * fine.g));

		// Scratches down to the primer, and rust where paint has come off
		float line = max(wear_scratch(at, 1.9, scratches * 0.5, 0.0022, 0.35, pixel), 0.7 * wear_scratch(at + 7.0, 0.7, scratches * 0.28, 0.0010, 0.7, pixel));
		wear_cover(s, mix(vec3(0.28, 0.27, 0.25), WEAR_RUST, step(0.6, fract(seed * 31.0 + floor(at.x)))), 0.8, 0.8 * wall * line * (1.0 - smoothstep(1.3, 2.0, height)));
		float chips = smoothstep(1.02 - 0.17 * scratches, 1.05 - 0.13 * scratches, 0.55 * middle.g + 0.5 * fine.a);
		wear_cover(s, WEAR_RUST * (0.6 + 0.7 * fine.g), 0.95, 0.85 * hold * chips * (1.0 - smoothstep(0.0, 0.5, height)));

		// The faces of the buffers: 1750 mm apart and about 1060 mm above the rails (UIC 526 and EN 15551)
		if (abs(p.z) > half_length - 0.03 && n.z * sign(p.z) > 0.75) {
			vec2 face = vec2(abs(p.x) - 0.875, p.y - 1.06);
			if (abs(face.x) < 0.36 && abs(face.y) < 0.28) {
				vec2 which = vec2(sign(p.x) * 2.0 + sign(p.z) + 5.0, floor(seed * 4096.0));
				wear_buffer(s, face, which, buffers, fine, pixel);
			}
		}
	}
	colour = s.colour;
	roughness = s.roughness;
	metallic = s.metallic;
	alpha = s.alpha;
}
