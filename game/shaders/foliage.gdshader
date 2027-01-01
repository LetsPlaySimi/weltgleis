// Twigs with leaves on flat cards. The light comes through the leaves, and each has a tilt of its own.
shader_type spatial;
render_mode cull_disabled, depth_draw_opaque;
#include "weathering.gdshaderinc"

uniform sampler2D twigs : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D tilts : filter_linear_mipmap_anisotropic, repeat_disable;

uniform float through = 0.5;
instance uniform vec4 look = vec4(0.0);

varying float v_away;
varying vec4 v_look;

void vertex() {
	v_away = lod_distance(MODEL_MATRIX[3].xyz);
	v_look = INSTANCE_CUSTOM + look;
	// The wind moves the ends of the twigs most. UV2.x says how far a corner is from the branch.
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float gust = sin(TIME * 1.1 + world.x * 0.21 + world.z * 0.17) + 0.5 * sin(TIME * 2.7 + world.x * 0.9 + world.y);
	VERTEX.xz += UV2.x * 0.035 * gust * vec2(1.0, 0.6);
	if (lod_hidden(v_away)) VERTEX = vec3(0.0);
}

void fragment() {
	if (lod_dropped(v_away, FRAGCOORD.xy)) discard;
	vec4 pixel = texture(twigs, UV);
	// Small pictures lose the gaps and edges, so the limit has to follow.
	float level = textureQueryLod(twigs, UV).y;
	ALPHA = clamp((pixel.a * (1.0 + 0.22 * level) - 0.42) / max(fwidth(pixel.a), 0.0001) + 0.5, 0.0, 1.0);
	ALPHA_SCISSOR_THRESHOLD = 0.5;
	vec3 tilt = texture(tilts, UV).rgb * 2.0 - 1.0;

	// COLOR.r is how much light reaches this part of the crown, green and blue shift the colour.
	float seed = v_look.x;
	vec3 warm = mix(vec3(0.9, 1.0, 0.82), vec3(1.18, 1.05, 0.7), clamp(0.6 * v_look.w + 0.4 * COLOR.g, 0.0, 1.0));
	vec3 leaf = mix(vec3(dot(pixel.rgb, vec3(0.3, 0.6, 0.1))), pixel.rgb, 0.78) * vec3(0.92, 0.96, 1.05);
	ALBEDO = leaf * warm * (0.42 + 0.42 * COLOR.r) * (0.88 + 0.24 * seed);
	vec3 n = NORMAL;
	vec3 side = normalize(cross(n, vec3(0.0, 1.0, 0.01)));
	NORMAL = normalize(n * max(tilt.z, 0.3) + side * tilt.x * 0.8 + cross(side, n) * tilt.y * 0.8);
	BACKLIGHT = pixel.rgb * vec3(0.95, 1.05, 0.5) * through * COLOR.r;
	AO = 0.3 + 0.7 * COLOR.r;
	AO_LIGHT_AFFECT = 0.35;
#ifdef GLOSS
	// Leaves have a skin of wax that is thinner along the veins.
	ROUGHNESS = clamp(0.78 - 0.9 * dot(pixel.rgb, vec3(0.3, 0.6, 0.1)) + 0.1 * seed, 0.5, 0.85);
	SPECULAR = 0.2 * COLOR.r;
#else
	ROUGHNESS = 0.8;
	SPECULAR = 0.12;
#endif
#ifdef TRANSLUCENT
	// Thin places let more through than veins and twigs. The light takes the colour of the leaf twice.
	BACKLIGHT = vec3(1.25, 1.3, 0.35) * through * (0.35 + 0.65 * COLOR.r) * smoothstep(0.01, 0.12, pixel.g);
#endif
#ifdef WILD
	// Less yellow, as in the pictures of the trees, which take over further away.
	ALBEDO = mix(vec3(dot(ALBEDO, vec3(0.3, 0.6, 0.1))), ALBEDO, 0.88) * vec3(0.88, 0.98, 1.05);
	BACKLIGHT *= vec3(0.62, 0.78, 0.85);
#endif
}

#ifdef TRANSLUCENT
void light() {
	float facing = dot(NORMAL, LIGHT);
	vec3 sun = ATTENUATION * LIGHT_COLOR / PI;
	DIFFUSE_LIGHT += clamp(facing, 0.0, 1.0) * sun;
	SPECULAR_LIGHT += shine(NORMAL, VIEW, LIGHT, ROUGHNESS) * SPECULAR_AMOUNT * sun;
	// What comes through is spread out, but most of it goes on in the direction of the light: a crown glows when the sun is behind it.
	float onwards = pow(clamp(dot(-VIEW, LIGHT), 0.0, 1.0), 5.0);
	DIFFUSE_LIGHT += BACKLIGHT * (0.75 * clamp(0.35 - 0.65 * facing, 0.0, 1.0) + 1.6 * onwards) * sun;
}
#endif
