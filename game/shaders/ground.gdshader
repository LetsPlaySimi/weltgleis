// Grass and earth for the showcase. The ground of the routes comes with the landscape.
shader_type spatial;
#include "weathering.gdshaderinc"

varying vec2 v_uv;
varying float v_away;

void vertex() {
	v_uv = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
	v_away = lod_distance((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
}

void fragment() {
	vec4 wide = texture(noise, v_uv / 64.0);
	vec4 clouds = texture(noise, v_uv / 9.0);
	Surface s = take_varied(GRASS, v_uv / 1.7, texture(noise, v_uv / 5.0).g);
	Surface far = take(GRASS, v_uv / 11.0);
	s.colour = mix(s.colour, far.colour, 0.5 * smoothstep(8.0, 60.0, v_away));
	// The picture shows a lawn in bright light. Beside a line the grass is duller, with dry stalks.
	s.colour = mix(vec3(dot(s.colour, vec3(0.3, 0.6, 0.1))), s.colour, 0.62);
	s.colour *= mix(vec3(0.55, 0.68, 0.55), vec3(0.84, 0.82, 0.64), clouds.r) * (0.8 + 0.4 * wide.r);
	s.colour = mix(s.colour, vec3(0.13, 0.1, 0.06), 0.35 * smoothstep(0.7, 1.0, clouds.g));
	ALBEDO = s.colour;
	ROUGHNESS = 1.0;
	SPECULAR = 0.15;
	NORMAL = bend(NORMAL, VERTEX, v_uv, s.slope * (1.0 - smoothstep(20.0, 60.0, v_away)));
}
