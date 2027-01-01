// The bed of the track. U and V are metres on the globe, the second pair is the distance from the middle of the track and the
// height above the rails. Red and green of the corners are how dirty and how neglected this stretch is.
shader_type spatial;
#include "weathering.gdshaderinc"

varying vec2 v_state;
varying float v_away;

void vertex() {
	v_state = COLOR.rg;
	v_away = lod_distance((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
}

#ifdef DEEP_BALLAST
global uniform vec3 sunwards;
const float DEEP = 0.032; // m from the top of the stones to the bottom of the gaps

// Metres below the top of the stones. Gaps are dark in the picture, so its brightness says how deep a place is.
float depth_at(vec2 uv, float level) {
	float k = textureLod(noise, uv / 4.0, 0.0).g * 8.0;
	vec3 a = textureLod(colours, vec3(uv / 1.6 + sin(vec2(3.0, 7.0) * floor(k)), float(BALLAST)), level).rgb;
	vec3 b = textureLod(colours, vec3(uv / 1.6 + sin(vec2(3.0, 7.0) * (floor(k) + 1.0)), float(BALLAST)), level).rgb;
	vec3 c = mix(a, b, smoothstep(0.42, 0.58, fract(k) + 0.45 * dot(b - a, vec3(1.0))));
	return DEEP * (1.0 - smoothstep(0.02, 0.3, dot(c, vec3(0.333))));
}
#endif

void fragment() {
	vec2 bed = UV;
#ifdef DEEP_BALLAST
	// The eye goes on into the bed until it meets a stone (parallax occlusion mapping). Only near, further away nobody can tell.
	float sunlit = 1.0;
	float deep = 1.0 - smoothstep(9.0, 16.0, v_away);
	if (deep > 0.0) {
		vec3 px = dFdx(VERTEX), py = dFdy(VERTEX);
		vec2 tx = dFdx(UV), ty = dFdy(UV);
		float area = tx.x * ty.y - tx.y * ty.x;
		if (abs(area) > 1e-12) {
			vec3 u = (px * ty.y - py * tx.y) / area, v = (py * tx.x - px * ty.x) / area;
			vec3 eye = normalize(VERTEX);
			// Stones and not the grain on them: a grain would stand there like a spike.
			// 128 texels for each repetition are enough for that, whatever size the texture has.
			float texels = float(textureSize(colours, 0).x);
			float level = max(max(0.0, log2(texels / 128.0)), log2(max(length(tx), length(ty)) / 1.6 * texels));
			vec2 along = vec2(dot(eye, u), dot(eye, v)) / max(-dot(eye, NORMAL), 0.25);
			const float STEPS = 14.0;
			float before = 0.0, at = 0.0, ground = depth_at(bed, level), above = ground;
			for (float i = 1.0; i <= STEPS && at < ground; i++) {
				before = at;
				above = ground - at;
				at = DEEP * i / STEPS;
				ground = depth_at(UV + along * at, level);
			}
			float below = at - ground;
			at = mix(before, at, clamp(above / max(above + below, 0.0001), 0.0, 1.0));
			bed += along * at * deep;
			// And from there towards the sun: stones shade each other.
			vec3 sun = normalize((VIEW_MATRIX * vec4(sunwards, 0.0)).xyz);
			vec2 to_sun = vec2(dot(sun, u), dot(sun, v)) / max(dot(sun, NORMAL), 0.2);
			for (float i = 1.0; i <= 5.0; i++) {
				float up = at * (1.0 - i / 5.0);
				sunlit = min(sunlit, 1.0 - smoothstep(0.0, 0.012, up - depth_at(bed + to_sun * (at - up), level)));
			}
			sunlit = mix(1.0, sunlit, deep);
		}
	}
#endif
	float x = abs(UV2.x);
	vec4 wide = texture(noise, UV / 32.0);
	vec4 clouds = texture(noise, UV / 8.0);
	vec4 patches = texture(noise, UV / 2.0);

	// The edge is not a line: single stones lie on the ground beside it.
	float grain = texture(noise, UV / 0.5).a;
	if (x > 2.88 + 0.16 * patches.r + 0.08 * grain) discard;

	Surface s = take_varied(BALLAST, bed / 1.6, texture(noise, bed / 4.0).g);
	Surface far = take(BALLAST, UV / 6.4 + 0.37);
	s.colour = mix(s.colour, far.colour, 0.35 * smoothstep(20.0, 80.0, v_away));
	// Basalt and greywacke are darker and bluer than the gravel of the picture.
	s.colour *= mix(vec3(0.6, 0.62, 0.67), vec3(0.88, 0.85, 0.82), clouds.r);
	s.colour *= 0.8 + 0.4 * wide.r;

	// Rust and brake dust settle beside the rails and between them.
	float beside = exp(-pow((x - 0.7535) / 0.42, 2.0));
	float between = 1.0 - smoothstep(0.7, 1.7, x);
	float dust = (0.32 + 0.6 * v_state.x) * (0.75 * beside + 0.45 * between) * (0.55 + 0.75 * patches.r) * (0.6 + 0.7 * wide.g);
	s.colour = mix(s.colour, BRAKE_DUST * 1.25 * (0.55 + 1.5 * dot(s.colour, vec3(1.3))), clamp(dust, 0.0, 0.88));

	// Fine dirt fills the gaps where nobody has cleaned the bed for years, and then something grows.
	float old = smoothstep(0.45, 0.95, v_state.y + 0.5 * (clouds.g - 0.5));
	float filled = clamp(old * smoothstep(0.35, 0.8, patches.g + 0.3 * smoothstep(1.2, 2.4, x)), 0.0, 1.0);
	s.colour = mix(s.colour, vec3(0.075, 0.06, 0.042) * (0.7 + 0.6 * grain), 0.75 * filled);
	s.slope *= 1.0 - 0.5 * filled;
	float green = smoothstep(1.7, 2.8, x + 0.9 * (clouds.g - 0.5)) * (0.25 + 0.75 * v_state.y) + 0.35 * old * smoothstep(0.75, 0.95, clouds.b);
	float moss = clamp(green * smoothstep(0.45, 0.8, patches.r * 0.6 + grain * 0.4), 0.0, 1.0);
	s.colour = mix(s.colour, vec3(0.07, 0.095, 0.022) * (0.5 + grain), 0.8 * moss);

#ifdef RELIEF
	// Stones shade each other: the gaps between them are deep, and their tops catch the light.
	float high = dot(s.colour, vec3(1.0));
	s.colour *= mix(1.0, mix(0.42, 1.18, smoothstep(0.05, 0.5, high)), 1.0 - smoothstep(40.0, 160.0, v_away));
#endif
#ifdef DEEP_BALLAST
	s.colour *= mix(0.42, 1.06, sunlit);
#endif
	ALBEDO = s.colour;
#ifdef GLOSS
	// Broken stone glitters where it is clean, dust and moss are dull.
	ROUGHNESS = clamp(mix(0.5 + 0.85 * s.roughness, 1.0, max(max(clamp(dust, 0.0, 1.0), filled), moss)), 0.65, 1.0);
	SPECULAR = 0.3;
#else
	ROUGHNESS = 0.95;
	SPECULAR = 0.25;
#endif
#ifdef RELIEF
	NORMAL = bend(NORMAL, VERTEX, UV, s.slope * 1.9 * (1.0 - smoothstep(70.0, 260.0, v_away)));
#else
	NORMAL = bend(NORMAL, VERTEX, UV, s.slope * 1.25 * (1.0 - smoothstep(30.0, 110.0, v_away)));
#endif
	// The gaps between the stones are dark.
	AO = mix(1.0, clamp(0.35 + 2.6 * dot(s.colour, vec3(1.0)), 0.3, 1.0), 0.5);
	AO_LIGHT_AFFECT = 0.4;
}
