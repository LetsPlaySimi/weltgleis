// Water that mirrors. The picture of the mirrored world comes from a second camera below the surface, see WaterMirror.cs. It takes the place of
// the sky in the light of the engine, so that how much is mirrored follows from the angle as with every other surface.
shader_type spatial;

global uniform vec4 globe;
global uniform float mirror_height;
uniform sampler2D noise : repeat_enable, filter_linear_mipmap;
uniform sampler2D mirrored : filter_linear_mipmap, repeat_disable;
// 0 as long as the second camera draws nothing.
uniform float seen = 0.0;

varying vec2 v_place;
varying float v_height;

void vertex() {
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_place = globe.xy + world.xz * vec2(globe.z, -globe.w);
	v_height = world.y;
}

void fragment() {
	float away = length(VERTEX);
	// Waves of three sizes that run in different directions, and places where the wind does not reach.
	vec2 swell = texture(noise, v_place / 23.0 + TIME * vec2(0.012, 0.007)).rg + texture(noise, v_place / 17.0 - TIME * vec2(0.009, 0.013)).gr - 1.0;
	vec2 waves = texture(noise, v_place / 5.1 + TIME * vec2(-0.03, 0.021)).rg + texture(noise, v_place / 3.7 + TIME * vec2(0.034, 0.027)).gr - 1.0;
	vec2 ripples = texture(noise, v_place / 0.9 + TIME * vec2(0.09, -0.06)).rg - 0.5;
	float calm = smoothstep(0.25, 0.8, texture(noise, v_place / 190.0).r);
	vec2 slope = (swell * 0.030 + waves * 0.035 * (1.0 - smoothstep(60.0, 500.0, away)) + ripples * 0.05 * (1.0 - smoothstep(8.0, 60.0, away))) * mix(0.35, 1.0, calm);
	vec3 up = normalize(vec3(-slope.x, 1.0, slope.y));
	NORMAL = normalize((VIEW_MATRIX * vec4(up, 0.0)).xyz);

	ALBEDO = mix(vec3(0.012, 0.024, 0.024), vec3(0.03, 0.042, 0.03), calm);
	METALLIC = 0.0;
	SPECULAR = 0.35;
	// What is too small or too far away for a wave of its own makes the surface duller.
	ROUGHNESS = mix(0.04, 0.22, smoothstep(30.0, 700.0, away)) * mix(0.7, 1.0, calm);

	// The camera looks from below, so left and right are exchanged. A slope moves things up and down more than sideways.
	vec2 at = vec2(1.0 - SCREEN_UV.x, SCREEN_UV.y) + vec2(slope.x, abs(slope.y) + slope.y) * vec2(0.45, 0.7) * clamp(12.0 / away + 0.35, 0.0, 1.0);
	float blurred = 1.0 + 2.5 * smoothstep(20.0, 500.0, away);
	vec3 there = textureLod(mirrored, clamp(at, vec2(0.002), vec2(0.998)), blurred).rgb;
	// Another lake at another height would show the wrong picture.
	float same = 1.0 - smoothstep(0.6, 2.0, abs(v_height - mirror_height));
	RADIANCE = vec4(there, seen * same);
}
