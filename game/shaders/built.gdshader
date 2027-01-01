#ifdef RELIEF
		vec2 joints = vec2(0.0);
#endif
// Houses, roads, walls and bridges: plain faces with a colour, and here what they are made of. See Skins.cs.
shader_type spatial;
render_mode cull_disabled;
#include "weathering.gdshaderinc"

global uniform vec4 globe; // see terrain.gdshader

#ifdef DEEP_WINDOWS
global uniform vec3 sunwards;
const float REVEAL = 0.16; // m that a window lies back in the wall
const float ROOM = 4.5;    // m from the window to the back of a room

// What one sees through a window: a room as a box, without any geometry. AT is the place on the pane from the middle of the bay, SIDEWAYS how
// far the eye moves along the wall for each metre that it goes in.
vec3 room(vec2 at, vec2 sideways, vec2 bay, float h) {
	vec2 wall = (sign(sideways) * 0.49 * bay - at) / (sideways + sign(sideways) * 0.0001 + 0.00001);
	float deep = min(min(max(wall.x, 0.0), max(wall.y, 0.0)), ROOM);
	vec2 hit = at + sideways * deep;
	vec3 paint = mix(vec3(0.62, 0.57, 0.47), h > 0.5 ? vec3(0.5, 0.56, 0.58) : vec3(0.66, 0.5, 0.38), fract(h * 7.3));
	if (deep >= ROOM) {
		// The back wall with a door or a cupboard, and a picture.
		float place = (fract(h * 13.7) - 0.5) * bay.x * 0.6;
		if (abs(hit.x - place) < 0.5 && hit.y < 0.75) paint *= vec3(0.42, 0.3, 0.2);
		else if (abs(hit.x - place - 1.1) < 0.3 && abs(hit.y - 0.3) < 0.25) paint *= vec3(0.3, 0.4, 0.5);
	} else if (wall.y < wall.x) paint = sideways.y > 0.0 ? vec3(0.7) : vec3(0.3, 0.2, 0.12);
	// Light comes in at the window only.
	return paint * mix(0.34, 0.07, smoothstep(0.0, ROOM, deep));
}
#endif

// The colour of everything and its skin, or white and -1 if each corner has its own.
uniform vec4 tint : source_color = vec4(1.0);
uniform int skin = -1;
uniform bool boxes = false;

const int S_PAINT = 0, S_CONCRETE = 1, S_PLASTER = 2, S_BRICK = 3, S_TILES = 4, S_TAR = 5, S_ASPHALT = 6, S_GRAVEL = 7, S_STONE = 8, S_SHEET = 9, S_WOOD = 10;

varying vec3 v_tint;
varying flat int v_skin;
varying vec2 v_uv;
varying vec2 v_ground;
varying flat vec2 v_size; // length and height of the wall of a house, or 0
varying float v_up;
varying float v_away;
#ifdef MIRRORED
varying float v_height;
#endif

void vertex() {
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 n = normalize((MODEL_NORMAL_MATRIX * NORMAL));
	v_tint = skin >= 0 ? tint.rgb : linear(COLOR.rgb);
	v_skin = skin >= 0 ? skin : int((1.0 - COLOR.a) * 16.0 + 0.5);
	v_ground = globe.xy + world.xz * vec2(globe.z, -globe.w);
	v_up = n.y;
	v_uv = UV;
	v_size = UV2;
	if (boxes) {
		// Metres on the sides of the box, whatever its size.
		vec3 at = VERTEX * vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
		v_uv = abs(NORMAL.x) > 0.5 ? vec2(at.z, at.y) : vec2(at.x, abs(NORMAL.y) > 0.5 ? at.z : at.y);
		v_size = vec2(0.0);
	}
	if (abs(n.y) > 0.9) v_uv = v_ground;
	v_away = lod_distance(world);
#ifdef MIRRORED
	v_height = world.y;
#endif
}

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

// 1 inside, 0 outside, soft over one pixel.
float inside(float x, float half_width, float pixel) {
	return clamp((half_width - abs(x)) / pixel + 0.5, 0.0, 1.0);
}

#if defined(RELIEF) || defined(GLOSS)
// The way down into a joint: which side of the stone falls off how steeply. AT is the place on the stone from -0.5 to 0.5, SIZE its metres.
vec2 joint_slope(vec2 at, vec2 size, float bevel) {
	vec2 gap = (0.5 - abs(at)) * size;
	return sign(at) * (1.0 - smoothstep(vec2(0.0), vec2(bevel), gap));
}
#endif

void fragment() {
#ifdef MIRRORED
	if (under_mirror(v_height, CAMERA_VISIBLE_LAYERS)) discard;
#endif
	vec2 uv = v_uv;
	vec2 pixel = max(fwidth(uv), vec2(0.0001));
	float coarse = max(pixel.x, pixel.y);
	vec4 clouds = texture(noise, uv / 6.4 + v_ground.yx / 256.0);
	vec4 patches = texture(noise, uv / 1.28);
	vec4 fine = texture(noise, uv / 0.32);
	vec3 colour = v_tint;
	vec2 slope = vec2(0.0);
	float roughness = 0.9, metallic = 0.0;
#ifdef GLOSS
	float glass = 0.0;
#endif
	float upright = 1.0 - smoothstep(0.3, 0.7, abs(v_up));
	// Rain leaves streaks on walls.
	float streaks = upright * smoothstep(0.55, 1.0, texture(noise, vec2(uv.x / 1.6, uv.y / 12.8)).g);

	if (v_skin == S_CONCRETE || v_skin == S_STONE) {
		Surface s = take(CONCRETE, uv / 2.0);
		colour *= s.colour / 0.475 * (0.8 + 0.4 * clouds.r);
		slope = s.slope;
		roughness = s.roughness;
		// Paths are trodden and never as light as a new wall.
		if (v_up > 0.9) colour *= 0.72;
		if (v_skin == S_STONE) {
			// Courses of cut stone.
			float row = floor(uv.y / 0.32);
			vec2 cell = vec2(uv.x / 0.64 + 0.5 * mod(row, 2.0) + 0.3 * hash(vec2(row, 3.0)), uv.y / 0.32);
			vec2 at = fract(cell) - 0.5;
			float stone = inside(at.x, 0.485, pixel.x / 0.64) * inside(at.y, 0.47, pixel.y / 0.32);
			float seen = 1.0 - smoothstep(0.05, 0.25, coarse);
			colour *= mix(1.0, (0.8 + 0.4 * hash(floor(cell))) * mix(0.55, 1.03, stone), seen);
#ifdef RELIEF
			slope += (joint_slope(at, vec2(0.64, 0.32), 0.035) * 0.9 + (vec2(hash(floor(cell) + 3.0), hash(floor(cell) + 7.0)) - 0.5) * 0.12 + (patches.rg - 0.5) * 0.5) * (1.0 - smoothstep(0.01, 0.035, coarse));
#endif
		}
		colour = mix(colour, SOOT * 2.5, 0.55 * streaks * (0.4 + 0.6 * clouds.g));
		colour = mix(colour, MOSS, 0.45 * smoothstep(0.62, 0.85, 0.65 * texture(noise, uv / 12.8 + 0.37).r + 0.35 * patches.r));
	} else if (v_skin == S_PLASTER || v_skin == S_BRICK) {
#ifdef RELIEF
		vec2 joints = vec2(0.0);
#endif
		if (v_skin == S_BRICK) {
			// The German normal format: 24 cm x 7.1 cm with joints of 1 cm.
			float row = floor(uv.y / 0.0833);
			vec2 cell = vec2(uv.x / 0.25 + 0.5 * mod(row, 2.0), uv.y / 0.0833);
			vec2 at = fract(cell) - 0.5;
			float brick = inside(at.x, 0.48, pixel.x / 0.25) * inside(at.y, 0.44, pixel.y / 0.0833);
			float seen = 1.0 - smoothstep(0.02, 0.08, coarse);
			colour *= mix(1.0, (0.72 + 0.56 * hash(floor(cell))), seen);
			colour = mix(colour, vec3(0.33, 0.31, 0.28), (1.0 - brick) * 0.7 * seen + 0.09 * (1.0 - seen));
#ifdef RELIEF
			joints = (joint_slope(at, vec2(0.25, 0.0833), 0.016) * vec2(0.85, 0.5) + (vec2(hash(floor(cell) + 3.0), hash(floor(cell) + 7.0)) - 0.5) * 0.14) * (1.0 - smoothstep(0.004, 0.014, coarse));
			// Little light reaches the bottom of a joint, least below the edge of the brick above it.
			colour *= 1.0 - (1.0 - brick) * mix(0.18, 0.32, smoothstep(0.0, 0.4, at.y)) * seen;
#endif
#ifdef GLOSS
			// Some bricks were burnt harder and shine a little. Mortar never does.
			roughness = mix(0.9, mix(1.0, 0.62 + 0.3 * hash(floor(cell) + 5.0), brick), seen);
#endif
		}
		colour *= (0.88 + 0.24 * clouds.r) * (0.95 + 0.1 * fine.r);
#ifdef RELIEF
		slope = joints + (fine.rg - 0.5) * (v_skin == S_PLASTER ? 0.5 : 0.35) + (patches.rg - 0.5) * 0.12;
#else
		slope = (fine.rg - 0.5) * 0.15;
#endif
		colour = mix(colour, colour * vec3(0.55, 0.52, 0.48), 0.6 * streaks * clouds.g + 0.5 * exp(-max(uv.y, 0.0) / 0.35));

		// ---- Windows, in rows and columns that fit the wall
		if (v_size.x > 2.2 && v_size.y > 2.2 && uv.y > 0.0 && uv.y < v_size.y) {
			float floors = max(1.0, floor(v_size.y / 2.6));
			float own = hash(floor(v_size * 10.0) + floor(v_tint.rg * 90.0));
			float bays = max(1.0, floor(v_size.x / (2.2 + 0.9 * own)));
			vec2 bay = v_size / vec2(bays, floors);
			vec2 cell = floor(uv / bay);
			vec2 at = uv - (cell + 0.5) * bay - vec2(0.0, 0.12);
			float h = hash(cell + own * 17.0);
			vec2 half_size = vec2(mix(0.45, 0.68, own), 0.68);
			// A door here and there on the ground floor, and some places without a window.
			if (cell.y < 0.5 && h > 0.86) { half_size = vec2(0.5, 1.05); at.y += 0.27; }
			if (h > 0.1) {
#ifdef DEEP_WINDOWS
				// The axes of the wall as the camera sees them, in metres, and from them the way of the eye into the wall.
				vec3 px = dFdx(VERTEX), py = dFdy(VERTEX);
				vec2 tx = dFdx(uv), ty = dFdy(uv);
				float area = tx.x * ty.y - tx.y * ty.x;
				vec2 sideways = vec2(0.0);
				float recessed = (1.0 - smoothstep(0.03, 0.09, coarse)) * step(1e-12, abs(area));
				float side = 0.0, shaded = 0.0;
				vec2 opening = half_size;
				vec2 on_wall = at;
				if (recessed > 0.0) {
					vec3 along = normalize((px * ty.y - py * tx.y) / area), up = normalize((py * tx.x - px * ty.x) / area);
					vec3 eye = normalize(VERTEX), face = normalize(NORMAL) * (dot(NORMAL, eye) > 0.0 ? -1.0 : 1.0);
					sideways = vec2(dot(eye, along), dot(eye, up)) / max(-dot(eye, face), 0.12);
					// Inside the opening the eye goes on until it meets its side or the window.
					if (all(lessThan(abs(at), opening))) {
						vec2 until = (sign(sideways) * opening - at) / (sideways + sign(sideways) * 0.0001 + 0.00001);
						float deep = min(until.x, until.y);
						side = step(deep, REVEAL) * recessed;
						at += sideways * min(deep, REVEAL) * recessed;
						// The sun does not reach all of the window.
						vec3 sun = normalize((VIEW_MATRIX * vec4(sunwards, 0.0)).xyz);
						float towards = dot(sun, face);
						vec2 lit = at + vec2(dot(sun, along), dot(sun, up)) / max(towards, 0.05) * REVEAL;
						shaded = towards > 0.0 ? 1.0 - inside(lit.x, opening.x, pixel.x + 0.01) * inside(lit.y, opening.y, pixel.y + 0.01) : 0.0;
						// The side that lies below is the ledge, the one above is always dark.
						if (side > 0.0) colour = mix(colour, until.x < until.y ? colour * 0.8 : (sideways.y < 0.0 ? vec3(0.5, 0.49, 0.47) : colour * 0.5), side);
					}
				}
#endif
				float frame = inside(at.x, half_size.x, pixel.x) * inside(at.y, half_size.y, pixel.y);
				float pane = inside(at.x, half_size.x - 0.07, pixel.x) * inside(at.y, half_size.y - 0.07, pixel.y) * (1.0 - inside(at.x, 0.035, pixel.x) * step(0.5, half_size.x));
				float ledge = inside(at.x, half_size.x + 0.08, pixel.x) * inside(at.y + half_size.y + 0.04, 0.04, pixel.y);
#ifdef DEEP_WINDOWS
				// Only in front of the wall there is a ledge, and on the sides of the opening neither frame nor pane.
				ledge = inside(on_wall.x, half_size.x + 0.08, pixel.x) * inside(on_wall.y + half_size.y + 0.04, 0.04, pixel.y);
				float not_wall = step(abs(on_wall.x), opening.x) * step(abs(on_wall.y), opening.y);
				frame = mix(frame, (1.0 - side) * not_wall, recessed);
				pane *= 1.0 - side;
#endif
				colour = mix(colour, vec3(0.42, 0.41, 0.39), ledge);
				colour = mix(colour, own > 0.75 ? vec3(0.12, 0.075, 0.04) : vec3(0.62, 0.62, 0.6), frame);
				// Curtains, dark rooms, or a shutter that is half down.
				float curtain = h > 0.45 ? smoothstep(0.35, 0.75, abs(at.x) / half_size.x + 0.25 * h) : 0.0;
				vec3 behind = mix(vec3(0.02, 0.024, 0.028), vec3(0.4, 0.39, 0.36), 0.55 * curtain);
#ifdef DEEP_WINDOWS
				behind = mix(behind, mix(room(at + vec2(0.0, 0.12), sideways, bay, h), vec3(0.4, 0.39, 0.36), 0.75 * curtain), recessed);
#endif
				float shutter = step(half_size.y * (1.0 - 1.6 * max(0.0, hash(cell.yx + own) - 0.62) / 0.38), at.y);
				behind = mix(behind, vec3(0.5, 0.49, 0.45) * (0.8 + 0.2 * step(0.5, fract(uv.y / 0.05))), shutter);
				colour = mix(colour, behind, pane);
				roughness = mix(roughness, mix(0.06, 0.7, shutter), pane);
				slope *= 1.0 - frame;
#ifdef RELIEF
				// The window lies back in the wall, and the frame stands out from the pane.
#ifdef DEEP_WINDOWS
				vec2 edge = vec2(1.0), rim = half_size - abs(at) - 0.07;
#else
				vec2 edge = half_size - abs(at), rim = edge - 0.07;
#endif
				slope += sign(at) * (-1.1 * (1.0 - smoothstep(vec2(0.0), vec2(0.02) + pixel, abs(edge))) + 0.7 * (1.0 - smoothstep(vec2(0.0), vec2(0.012) + pixel, abs(rim)))) * frame * (1.0 - smoothstep(0.02, 0.1, coarse));
				// The wall above and beside throws its shade on the pane.
				float deep = 1.0 - 0.6 * max(1.0 - smoothstep(0.0, 0.16, half_size.y - 0.07 - at.y), 0.6 * (1.0 - smoothstep(0.0, 0.1, half_size.x - 0.07 - abs(at.x))));
#ifndef DEEP_WINDOWS
				colour *= mix(1.0, deep, pane);
#else
				colour *= 1.0 - 0.62 * shaded * max(frame, side);
#endif
				// And the ledge on the wall below it.
				colour *= 1.0 - 0.45 * upright * (1.0 - frame) * inside(at.x, half_size.x + 0.08, pixel.x) * step(at.y, -half_size.y - 0.08) * smoothstep(-half_size.y - 0.24, -half_size.y - 0.08, at.y);
#endif
#ifdef GLOSS
				// Old panes are never quite even, so each mirrors something else.
				slope += (vec2(hash(cell + own), hash(cell + own + 4.0)) - 0.5) * 0.025 * pane * (1.0 - shutter);
				glass = pane * (1.0 - shutter);
#endif
			}
		}
	} else if (v_skin == S_TILES) {
		// Rows of clay tiles, each a small wave.
		vec2 cell = vec2(uv.x / 0.21, uv.y / 0.34);
		vec2 at = fract(cell);
		float seen = 1.0 - smoothstep(0.04, 0.16, coarse);
		colour *= mix(1.0, (0.78 + 0.44 * hash(floor(cell))) * (1.0 - 0.55 * smoothstep(0.82, 1.0, 1.0 - at.y)) * (0.86 + 0.2 * sin(at.x * TAU)), seen);
		colour *= 0.78 + 0.44 * clouds.r;
		colour = mix(colour, MOSS * 1.4, 0.55 * smoothstep(0.68, 1.0, 0.6 * patches.r + 0.5 * clouds.g));
		slope = vec2(cos(at.x * TAU) * 0.7, 0.3) * seen;
		roughness = 0.8;
#ifdef RELIEF
		slope = vec2(cos(at.x * TAU) * 1.0, 0.35 - 1.3 * smoothstep(0.88, 1.0, 1.0 - at.y)) * seen + (fine.rg - 0.5) * 0.2;
#endif
#ifdef GLOSS
		roughness = mix(0.8, mix(0.48, 0.95, clamp(0.7 * patches.r + 0.4 * hash(floor(cell) + 2.0), 0.0, 1.0)), seen);
#endif
	} else if (v_skin == S_ASPHALT || v_skin == S_TAR) {
		Surface s = take_varied(ASPHALT, uv / 2.0, patches.g);
		colour *= s.colour / 0.175 * (0.8 + 0.4 * clouds.r);
		// Repaired places and cracks that were filled with tar.
		colour *= mix(1.0, 0.72, smoothstep(0.8, 0.82, texture(noise, uv / 25.6).g) * 0.8);
		colour = mix(colour, vec3(0.03), 0.4 * smoothstep(0.972, 0.99, texture(noise, uv / 12.8).b) * smoothstep(0.55, 0.75, texture(noise, uv / 51.2).r) * (1.0 - smoothstep(30.0, 90.0, v_away)));
		slope = s.slope;
		roughness = s.roughness;
	} else if (v_skin == S_GRAVEL) {
		Surface s = take_varied(BALLAST, uv / 0.64, patches.g);
		colour *= mix(vec3(1.0), vec3(dot(s.colour, vec3(0.333))) / 0.118, 0.65) * (0.8 + 0.4 * clouds.r);
		slope = s.slope * 0.7;
#ifdef GLOSS
		roughness = clamp(0.35 + 0.9 * s.roughness, 0.5, 1.0);
#endif
#ifdef RELIEF
		slope = s.slope * 1.4;
#endif
	} else if (v_skin == S_SHEET) {
		// Steel sheet with folds from top to bottom.
		float seen = 1.0 - smoothstep(0.05, 0.12, pixel.x);
		float wave = sin(uv.x / 0.25 * TAU);
		colour *= mix(1.0, 0.92 + 0.1 * smoothstep(-0.4, 0.4, wave), seen) * (0.86 + 0.28 * clouds.r);
		slope = vec2(clamp(cos(uv.x / 0.25 * TAU) * 2.0, -0.8, 0.8) * seen, 0.0);
		colour = mix(colour, vec3(0.16, 0.08, 0.04), 0.35 * streaks * clouds.g);
		roughness = 0.55;
		metallic = 0.2;
#ifdef GLOSS
		roughness = mix(0.35, 0.75, clamp(0.6 * clouds.r + 0.5 * streaks, 0.0, 1.0));
		metallic = 0.45;
#endif
	} else if (v_skin == S_WOOD) {
		Surface s = take(WOOD, uv.yx);
		colour *= s.colour / 0.133 * (0.8 + 0.4 * clouds.r);
		slope = s.slope;
#ifdef GLOSS
		roughness = 0.35 + 0.7 * s.roughness;
#endif
	} else {
		Surface s = take(PAINT, uv / 0.64);
		colour *= s.colour / 0.726 * (0.9 + 0.2 * clouds.r);
		colour = mix(colour, SOOT * 3.0, 0.3 * streaks * clouds.g);
		roughness = 0.65;
		slope = s.slope * 0.5;
	}
	ALBEDO = colour;
	ROUGHNESS = roughness;
	METALLIC = metallic;
#ifdef GLOSS
	// Two panes mirror twice as much as one surface of glass.
	SPECULAR = mix(0.35, 1.0, glass);
	ROUGHNESS = mix(ROUGHNESS, 0.03, glass);
	METALLIC = max(METALLIC, 0.22 * glass);
#else
	SPECULAR = 0.35;
#endif
#ifdef RELIEF
	NORMAL = bend(NORMAL, VERTEX, v_uv, slope * (1.0 - smoothstep(80.0, 260.0, v_away)));
#else
	NORMAL = bend(NORMAL, VERTEX, v_uv, slope * (1.0 - smoothstep(25.0, 80.0, v_away)));
#endif
}
