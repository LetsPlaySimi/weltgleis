// The body of surface.gdshader and surface_long.gdshader.
#include "weathering.gdshaderinc"

// Seed, dirt, decay and shade, each from 0 to 1. In a MultiMesh they are the custom data instead.
instance uniform vec4 look = vec4(0.0);

// The order of the enum Mat in ModelBuilder.cs.
const int M_ZINC = 0, M_PAINT = 1, M_RUST = 2, M_POLISHED = 3, M_CONCRETE = 4, M_WOOD = 5, M_GLASS = 6, M_SHEET = 7, M_CERAMIC = 8, M_RUBBER = 9, M_ALUMINIUM = 10, M_BARK_BIRCH = 11, M_BARK_ROUGH = 12, M_STONE = 13;
const int LAYER_OF[14] = { ZINC, PAINT, RUST_DARK, ZINC, CONCRETE, WOOD, PAINT, PAINT, PAINT, PAINT, ZINC, BARK_SMOOTH, BARK_ROUGH, CONCRETE };
// Metres that the texture covers.
const float SIZE_OF[14] = { 0.5, 0.5, 1.0, 0.5, 2.0, 1.0, 1.0, 0.5, 0.25, 0.5, 0.5, 1.0, 1.0, 0.7 };
const float METAL_OF[14] = { 0.75, 0.0, 0.25, 1.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.85, 0.0, 0.0, 0.0 };

// The average of each texture, taken out so that a part has just the colour that it was given.
const float AVERAGE_OF[14] = { 0.514, 0.726, 0.06, 0.514, 0.475, 0.133, 0.726, 0.726, 0.726, 0.726, 0.514, 1.0, 1.0, 0.475 };

varying vec3 v_tint;
varying vec4 v_look;
varying flat int v_mat;
varying vec3 v_wear;  // edge, runs of rust, open sky
varying vec3 v_local; // m, the height is above the rails
varying vec3 v_local_normal;
varying float v_north;
varying float v_away;

void vertex() {
#ifdef LONG
	v_away = lod_distance((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
#else
	v_away = lod_distance(MODEL_MATRIX[3].xyz);
#endif
	v_look = look + INSTANCE_CUSTOM;
	v_tint = linear(COLOR.rgb);
	v_mat = int(CUSTOM0.x * 255.0 + 0.5);
	v_wear = CUSTOM0.yzw;
	v_local = vec3(VERTEX.x, UV2.x, VERTEX.z);
	v_local_normal = NORMAL;
	v_north = -normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz).z;
#ifndef LONG
	if (lod_hidden(v_away)) VERTEX = vec3(0.0);
#endif
}

void fragment() {
	if (lod_dropped(v_away, FRAGCOORD.xy)) discard;
	float seed = v_look.x, dirt = v_look.y, decay = v_look.z;
	vec3 tint = v_tint / AVERAGE_OF[v_mat];
	float edge = v_wear.x, runs = v_wear.y, open = v_wear.z;
	float height = v_local.y;
	vec3 n = normalize(v_local_normal);
	float upright = 1.0 - smoothstep(0.4, 0.8, abs(n.y));
	float up = smoothstep(0.3, 0.8, n.y);

	vec2 shift = vec2(seed * 7.31, seed * 3.77);
	vec2 uv = UV;
	vec4 clouds = texture(noise, uv / 3.0 + shift);
	vec4 patches = texture(noise, uv / 0.9 - shift);
	vec4 fine = texture(noise, uv / 0.22 + shift);

	int layer = LAYER_OF[v_mat];
	Surface s = take(layer, uv / SIZE_OF[v_mat] + shift);
	s.metallic = METAL_OF[v_mat];
	float shade = 0.9 + 0.2 * v_look.w;
	bool metal = v_mat <= M_POLISHED || v_mat == M_ALUMINIUM || v_mat == M_SHEET;

	if (v_mat == M_ZINC) {
		s.colour *= tint * shade * mix(1.0, 0.72, dirt);
		// Old zinc is dull, with white spots.
		s.roughness = mix(s.roughness, 0.72, 0.35 + 0.5 * decay);
		s.metallic *= 1.0 - 0.45 * decay;
		cover(s, vec3(0.52, 0.53, 0.52), 0.85, 0.5 * smoothstep(0.7, 1.0, patches.r) * (0.3 + dirt));
	} else if (v_mat == M_PAINT || v_mat == M_SHEET) {
		// The sun bleaches what faces it.
		float bleached = clamp(decay * 0.5 + 0.25 * clouds.r * decay, 0.0, 0.6) * (0.5 + 0.5 * open);
		float grey = dot(tint, vec3(0.3, 0.6, 0.1));
		vec3 paint = mix(tint, mix(tint, vec3(grey), 0.4) * 1.15 + 0.03, bleached);
		s.colour *= paint * shade * (0.92 + 0.16 * clouds.g);
		s.roughness = mix(s.roughness, 0.8, bleached);
	} else if (v_mat == M_RUST) {
		// The texture gives the spots, the part its colour.
		s.colour = mix(vec3(dot(s.colour, vec3(0.45, 0.4, 0.15))), s.colour, 0.18) * tint * shade * (0.65 + 0.7 * clouds.r);
		s.roughness = max(s.roughness, 0.72);
	} else if (v_mat == M_POLISHED) {
		s.colour = v_tint * (0.9 + 0.1 * fine.r);
		s.roughness = 0.2 + 0.14 * patches.g;
		s.slope *= 0.15;
	} else if (v_mat == M_GLASS) {
		s.colour = v_tint;
		s.roughness = 0.06 + 0.25 * dirt * clouds.r;
		s.slope *= 0.1;
	} else if (v_mat == M_CERAMIC) {
		s.colour *= tint * shade;
		s.roughness = 0.18 + 0.4 * dirt;
		s.slope *= 0.2;
	} else if (v_mat == M_BARK_BIRCH) {
		// White paper with dark dashes, and black cracks near the ground.
		float foot = smoothstep(2.6, 0.2, height + 1.8 * (clouds.r - 0.5));
		vec3 white = mix(vec3(0.36, 0.33, 0.28), vec3(0.8, 0.78, 0.72), smoothstep(0.02, 0.3, s.colour.r));
		white *= mix(vec3(1.0), vec3(0.95, 0.82, 0.7), 0.5 * clouds.g);
		Surface rough = take(BARK_ROUGH, uv / 1.0 + shift);
		float black = max(foot * smoothstep(0.75, 0.35, rough.colour.r + 0.25 * (patches.g - 0.5)), 0.9 * smoothstep(0.86, 0.93, patches.g) * smoothstep(0.35, 0.7, clouds.r));
		s.colour = mix(white, rough.colour * 0.22, black) * v_tint;
		s.slope = mix(s.slope * 0.7, rough.slope, black);
		s.roughness = 0.85;
	} else if (v_mat == M_WOOD) {
		s.colour *= tint * shade * (0.7 + 0.6 * clouds.r);
		s.colour *= mix(1.0, 0.25, smoothstep(0.75, 0.95, texture(noise, vec2(uv.x / 5.0, uv.y / 0.35) + shift).b) * (0.3 + decay));
	} else {
		s.colour *= tint * shade * (0.86 + 0.28 * clouds.r);
	}

	// ---- Paint and zinc come off at edges first, and there is rust below.
	if (v_mat == M_PAINT || v_mat == M_ZINC || v_mat == M_SHEET) {
		float strength = v_mat == M_PAINT ? 1.0 : (v_mat == M_SHEET ? 0.7 : 0.45);
		float weak = 0.62 * patches.g + 0.38 * fine.r + 0.42 * edge * strength;
		float limit = 1.3 - 0.42 * decay * strength;
		float gone = smoothstep(limit, limit + 0.03, weak);
		if (weak > limit - 0.12) {
			Surface rust = take(RUST, uv / 0.6 + shift);
			rust.colour *= vec3(0.3, 0.27, 0.25) + 0.25 * fine.r;
			// Around the hole the paint is stained.
			s.colour = mix(s.colour, s.colour * vec3(0.75, 0.52, 0.36), 0.7 * smoothstep(limit - 0.12, limit, weak));
			s.colour = mix(s.colour, rust.colour, gone);
			s.slope = mix(s.slope, rust.slope, gone);
			s.roughness = mix(s.roughness, 0.92, gone);
			s.metallic *= 1.0 - gone;
		}
	}

	// ---- Runs, straight down from where water leaves an edge or a bolt
	float along = dot(v_local.xz, vec2(-n.z, n.x)) + seed * 13.0;
	float threads = texture(noise, vec2(along * 2.1, v_local.y * 0.07 + seed)).g * 0.65 + texture(noise, vec2(along * 7.0, v_local.y * 0.16)).r * 0.35;
	float run = upright * smoothstep(0.62 - 0.25 * decay, 0.95, threads) * runs;
	if (metal || runs > 0.0) cover(s, vec3(0.2, 0.082, 0.028) * (0.6 + 0.8 * fine.g), 0.9, clamp(run * (0.35 + 1.1 * decay), 0.0, 0.85));
	float soot_run = upright * smoothstep(0.55, 1.0, threads) * (v_mat == M_CONCRETE ? 0.75 : 0.35) * dirt;
	cover(s, SOOT * 1.6, 0.95, soot_run);

	// ---- Dirt: more near the ground and on what lies flat, less where rain washes
	float low = exp(-max(height, 0.0) / 0.8);
	if (v_mat == M_STONE) dirt *= 0.3;
	float grime = dirt * (0.18 + 0.5 * low + 0.35 * up) * (0.35 + 1.0 * clouds.g) + 0.35 * dirt * (1.0 - open);
	cover(s, SOOT * (1.0 + clouds.r), 0.95, clamp(grime, 0.0, 0.8));
	float dust = (0.25 + 0.75 * dirt) * exp(-max(height, 0.0) / 1.1) * (0.55 + 0.45 * up) * (0.5 + patches.r * 0.8);
	if (v_mat != M_BARK_BIRCH && v_mat != M_BARK_ROUGH) cover(s, BRAKE_DUST * (0.7 + 0.6 * fine.g), 0.95, clamp(dust * (v_mat == M_CONCRETE || v_mat == M_WOOD ? 1.05 : 0.75), 0.0, 0.85) * (v_mat == M_POLISHED ? 0.0 : 1.0));

	// ---- Moss where it stays wet: on the north side, on top and near the ground, never on bare metal
	if (!metal && v_mat != M_GLASS && v_mat != M_RUBBER && v_mat != M_CERAMIC) {
		float wet = 0.45 * up + 0.3 * smoothstep(0.2, 0.9, v_north) + 0.45 * exp(-max(height, 0.0) / 0.5);
		float moss = smoothstep(0.92 - 0.55 * dirt * wet, 1.25 - 0.55 * dirt * wet, 0.6 * patches.r + 0.5 * fine.g);
		cover(s, MOSS * (0.6 + 0.9 * fine.r), 1.0, clamp(moss * 1.4, 0.0, 0.9));
	}

	ALBEDO = s.colour;
	METALLIC = s.metallic;
	ROUGHNESS = clamp(s.roughness, 0.05, 1.0);
	SPECULAR = metal && v_mat != M_PAINT && v_mat != M_SHEET ? 0.5 : 0.4;
	AO = mix(0.45, 1.0, open);
	AO_LIGHT_AFFECT = 0.3;
#ifdef GLOSS
	// Dirt lies in spots, and between them the surface keeps its gloss. Rails are drawn bright along their length.
	ROUGHNESS = clamp(ROUGHNESS * (0.8 + 0.4 * patches.r) - (v_mat == M_PAINT || v_mat == M_SHEET ? 0.08 : 0.0), 0.05, 1.0);
	if (v_mat == M_POLISHED) ROUGHNESS = 0.12 + 0.2 * texture(noise, vec2(uv.x / 0.05, uv.y / 4.0)).a;
#endif
#ifdef RELIEF
	NORMAL = bend(NORMAL, VERTEX, UV, s.slope * 1.3 * (1.0 - smoothstep(60.0, 180.0, v_away)));
#else
	NORMAL = bend(NORMAL, VERTEX, UV, s.slope * (1.0 - smoothstep(25.0, 70.0, v_away)));
#endif
}
