// The landscape. The corners of the mesh say which colour the ground has on average, the textures what it looks like from close by.
shader_type spatial;
#include "weathering.gdshaderinc"

// Metres east and north of the origin of the scene, and metres of the surface for each metre of the scene. See SurfaceGrid.cs.
global uniform vec4 globe;

varying vec2 v_uv;
varying vec3 v_base;
varying float v_away;
varying vec3 v_normal;
varying float v_height;
#ifdef WILD
varying vec3 v_raw;
#endif
#ifdef TRANSLUCENT
varying float v_grows;
#endif

void vertex() {
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_uv = globe.xy + world.xz * vec2(globe.z, -globe.w);
	v_base = linear(COLOR.rgb);
#ifdef WILD
	v_raw = v_base;
#endif
	// The colours were chosen for flat faces. With blades of grass and their shadows they would be too strong.
	float grows = smoothstep(-0.012, 0.025, v_base.g - v_base.r);
	v_base *= mix(vec3(0.84, 0.88, 0.96), vec3(1.0), grows);
	v_base = mix(v_base, mix(vec3(dot(v_base, vec3(0.3, 0.6, 0.1))), v_base, 0.72) * vec3(1.12, 0.93, 1.0), grows);
	v_away = lod_distance(world);
	v_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	v_height = world.y;
#ifdef TRANSLUCENT
	v_grows = grows;
#endif
}

void fragment() {
#ifdef MIRRORED
	if (under_mirror(v_height, CAMERA_VISIBLE_LAYERS)) discard;
#endif
#ifdef WILD
	// Scans of turf, soil and fallen leaves push through each other: whichever stands higher at a place is what is seen there.
	Wild ground = wild_ground(v_raw, v_uv);
	vec3 colour = ground.colour;
	vec2 slope = vec2(0.0);
	float shade = 1.0;
	float near = 1.0 - smoothstep(110.0, 260.0, v_away);
	vec4 wide = texture(noise, v_uv / 64.0), clouds = texture(noise, v_uv / 12.8);
	if (near > 0.0) {
		vec3 n = abs(v_normal);
		vec2 uv = n.y > 0.8 ? v_uv : mix(vec2(n.x > n.z ? v_uv.y : v_uv.x, v_height), v_uv, smoothstep(0.55, 0.8, n.y));
		float patch = 0.6 * texture(noise, v_uv / 3.1).g + 0.4 * clouds.b;
		// Nobody finds the repetition once a blade is smaller than a pixel.
		Surface turf;
		if (v_away < 45.0) turf = take_varied(TURF, uv / 1.9, texture(noise, uv / 6.1).g);
		else turf = take(TURF, uv / 1.9);
		vec3 turf_colour = turf.colour / vec3(0.0404, 0.0712, 0.0168);
		turf_colour = mix(vec3(dot(turf_colour, vec3(0.3, 0.6, 0.1))), turf_colour, 0.7);
		Surface bare = take(SOIL, uv.yx / 2.3);
		vec3 bare_colour = bare.colour * vec3(0.52, 0.56, 0.6);
		if (ground.wood > 0.02) {
			Surface leaves = take(LITTER, uv / 1.7 + 0.2 * clouds.r);
			bool above = leaves.roughness + 0.5 > bare.roughness + smoothstep(0.55, 0.8, patch);
			float there = ground.wood * (above ? 1.0 : 0.25);
			bare_colour = mix(bare_colour, leaves.colour * vec3(0.9, 0.95, 1.0), there);
			bare.slope = mix(bare.slope, leaves.slope, there);
			bare.roughness = mix(bare.roughness, leaves.roughness, there);
		}
		// On grey ground in towns and yards lies gravel.
		float gravel = (1.0 - ground.field) * (1.0 - ground.grows) * smoothstep(1.9, 1.3, v_raw.r / max(v_raw.b, 0.001));
		if (gravel > 0.02) {
			Surface stones = take_varied(BALLAST, uv / 0.64, texture(noise, uv / 2.56).g);
			bare_colour = mix(bare_colour, v_raw * stones.colour / 0.118, gravel);
			bare.slope = mix(bare.slope, stones.slope, gravel);
		}
		// Furrows and rows of a field, as long as they are wider than a pixel.
		float row = 0.5 + 0.5 * sin(ground.rows.x * TAU / 0.5);
		float ridge = ground.field * (1.0 - smoothstep(25.0, 70.0, v_away));
		float cover = ground.grows * (1.0 - 0.65 * ground.wood) + 0.35 * (patch - 0.62) - 0.35 * smoothstep(0.66, 0.8, patch);
		cover += ridge * 0.4 * (row - 0.6);
		float high = turf.roughness * 0.6 + cover * 1.5 - 0.55, low = bare.roughness * 0.6 + 0.25;
		float grass = smoothstep(-0.12, 0.12, high - low);
		colour = mix(bare_colour, ground.colour * turf_colour, grass);
		slope = mix(bare.slope, turf.slope * 1.2, grass) * (1.0 - smoothstep(50.0, 160.0, v_away));
		// It is dark at the bottom of the grass and at the edge, where the higher one stands over the lower one.
		shade = mix(0.55 + 0.6 * bare.roughness, 0.42 + 1.15 * turf.roughness, grass) * (1.0 - 0.3 * (1.0 - grass) * smoothstep(-0.45, -0.1, high - low));
		colour = mix(ground.colour, colour * shade, near);
	}
	// The tracks of the tractor are the only thing that one sees from afar.
	float lane = abs(mod(ground.rows.x, 21.0) - 10.5);
	colour *= 1.0 - 0.3 * ground.field * (1.0 - smoothstep(0.18, 0.4, abs(lane - 0.9))) * (1.0 - smoothstep(150.0, 400.0, v_away));
	colour *= 0.86 + 0.28 * wide.r;
	ALBEDO = colour;
	ROUGHNESS = mix(1.0, 0.92, near);
	SPECULAR = 0.2;
	AO = mix(1.0, clamp(shade + 0.15, 0.0, 1.0), near);
	AO_LIGHT_AFFECT = 0.3;
	vec2 humps = (vec2(clouds.g, wide.b) - 0.5) * 0.22 + (texture(noise, v_uv / 6.4).rg - 0.5) * 0.35;
	NORMAL = bend(NORMAL, VERTEX, v_uv, slope * 1.5 + humps * (1.0 - smoothstep(150.0, 600.0, v_away)));
#else
	vec4 wide = texture(noise, v_uv / 64.0);
	vec4 clouds = texture(noise, v_uv / 12.8);
	// Where green is stronger than red something grows, otherwise there is earth, sand or a ripe field.
	float green = smoothstep(-0.012, 0.025, v_base.g - v_base.r);
	vec3 detail = vec3(1.0);
	vec2 slope = vec2(0.0);
	float near = 1.0 - smoothstep(90.0, 260.0, v_away);
#ifdef GLOSS
	float gloss = 0.85;
#endif
	if (near > 0.0) {
		// On steep banks the pattern would be stretched, so there it is laid on from the side.
		vec3 n = abs(v_normal);
		float steep = smoothstep(0.88, 0.76, n.y);
		vec2 side = vec2(n.x > n.z ? v_uv.y : v_uv.x, v_height);
		vec4 grain = mix(texture(noise, v_uv / 1.6), texture(noise, side / 1.6), steep);
		vec4 fine = mix(texture(noise, v_uv / 0.4), texture(noise, side / 0.4), steep);
		Surface grass = take_varied(GRASS, v_uv / 1.6, texture(noise, v_uv / 5.12).g);
		vec3 meadow = grass.colour / vec3(0.0858, 0.1077, 0.0253);
		meadow = mix(vec3(dot(meadow, vec3(0.3, 0.6, 0.1))), meadow, 0.6);
		vec3 earth = vec3(0.5 + 0.45 * grain.r + 0.35 * fine.a);
		// Grey ground in towns and yards is gravel, brown ground hardly has stones.
		Surface stones = take_varied(BALLAST, v_uv / 0.64, texture(noise, v_uv / 2.56).g);
		float gravel = 0.75 * smoothstep(1.7, 1.1, v_base.r / max(v_base.b, 0.001));
		earth = mix(earth, vec3(dot(stones.colour, vec3(0.333)) / 0.118), gravel);
		detail = mix(earth, meadow, green);
#ifdef GLOSS
		gloss = 0.5 + 0.7 * grass.roughness;
#endif
		slope = mix(mix((grain.rg - 0.5) * 0.7 + (fine.rg - 0.5) * 0.5, stones.slope * 0.7, gravel), grass.slope, green);
		detail = mix(vec3(1.0), detail, near);
	}
	vec3 colour = v_base * detail;
	// Dry stalks and lush places, and further away nothing but large patches.
	colour *= mix(mix(vec3(0.88, 0.94, 0.84), vec3(1.22, 1.08, 1.02), clouds.r), vec3(0.82 + 0.36 * clouds.r), 1.0 - green) * (0.84 + 0.32 * wide.r);
	colour = mix(colour, vec3(0.13, 0.1, 0.06), 0.25 * green * smoothstep(0.75, 1.0, clouds.g));
#ifdef RELIEF
	// Between the blades it is dark.
	float deep = dot(detail, vec3(0.333));
	colour *= mix(1.0, mix(0.6, 1.15, smoothstep(0.35, 1.3, deep)), near);
#endif
	ALBEDO = colour;
#ifdef GLOSS
	// Blades shine a little, dry earth does not. From far away only the average is left.
	ROUGHNESS = mix(1.0, mix(0.95, gloss, green), near);
	SPECULAR = mix(0.15, 0.3, green * near);
#else
	ROUGHNESS = 1.0;
	SPECULAR = 0.15;
#endif
#ifdef RELIEF
	// Seen further away, and with humps that are larger than a blade of grass.
	vec2 humps = (vec2(clouds.g, wide.b) - 0.5) * 0.18 + (texture(noise, v_uv / 6.4).rg - 0.5) * 0.3;
	NORMAL = bend(NORMAL, VERTEX, v_uv, slope * 1.8 * (1.0 - smoothstep(60.0, 200.0, v_away)) + humps * (1.0 - smoothstep(150.0, 600.0, v_away)));
#else
	NORMAL = bend(NORMAL, VERTEX, v_uv, slope * (1.0 - smoothstep(20.0, 60.0, v_away)));
#endif
#endif
}

#ifdef TRANSLUCENT
void light() {
	DIFFUSE_LIGHT += clamp(dot(NORMAL, LIGHT), 0.0, 1.0) * ATTENUATION * LIGHT_COLOR / PI;
	SPECULAR_LIGHT += shine(NORMAL, VIEW, LIGHT, ROUGHNESS) * SPECULAR_AMOUNT * ATTENUATION * LIGHT_COLOR / PI;
	// Whoever looks towards the sun sees the light that has come through the blades.
	float against = pow(clamp(dot(-VIEW, LIGHT) * 0.5 + 0.5, 0.0, 1.0), 6.0);
	DIFFUSE_LIGHT += v_grows * against * (1.0 - 0.6 * abs(dot(NORMAL, VIEW))) * vec3(1.05, 1.15, 0.45) * ATTENUATION * LIGHT_COLOR / PI * 0.8;
}
#endif
