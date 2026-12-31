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

void fragment() {
	float x = abs(UV2.x);
	vec4 wide = texture(noise, UV / 32.0);
	vec4 clouds = texture(noise, UV / 8.0);
	vec4 patches = texture(noise, UV / 2.0);

	// The edge is not a line: single stones lie on the ground beside it.
	float grain = texture(noise, UV / 0.5).a;
	if (x > 2.88 + 0.16 * patches.r + 0.08 * grain) discard;

	Surface s = take_varied(BALLAST, UV / 1.6, texture(noise, UV / 4.0).g);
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
