// Tufts of grass around the camera, see GrassField.cs. Every blade is a real face, so its edge is smoothed like that of everything else. The
// colour is that of the ground below, so that the meadow goes on where the blades end.
shader_type spatial;
render_mode cull_disabled;
#include "weathering.gdshaderinc"

global uniform vec4 globe; // see terrain.gdshader
uniform float reach = 45.0;

varying vec3 v_colour;
varying float v_up;

void vertex() {
	// COLOR of the blade: red says how far up a corner is. INSTANCE_CUSTOM: the colour of the ground and a number of its own.
	float up = COLOR.r, own = INSTANCE_CUSTOM.a;
	vec3 root = MODEL_MATRIX[3].xyz;
	float away = distance(root, lod_eye.xyz);
	// The further away, the fewer tufts, and those that are left are broader. At the end they sink into the ground.
	float last = reach * mix(0.35, 1.0, own);
	float there = 1.0 - smoothstep(last * 0.75, last, away);
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world.xz += (world.xz - root.xz) * smoothstep(6.0, reach, away) * 1.6;
	float gust = sin(TIME * 1.3 + root.x * 0.19 + root.z * 0.23) + 0.6 * sin(TIME * 3.1 + root.x * 1.1 + root.z * 0.7);
	world.xz += vec2(0.05, 0.03) * gust * up * up * length(MODEL_MATRIX[1].xyz) * 2.0;
	world.y = root.y + (world.y - root.y) * there;
	VERTEX = (inverse(MODEL_MATRIX) * vec4(world, 1.0)).xyz;
	// Lit like the ground, a little like a blade.
	NORMAL = normalize(mix(vec3(0.0, 1.0, 0.0), NORMAL, 0.25));
	float dry = smoothstep(0.6, 1.0, fract(own * 17.3));
	vec3 ground = linear(INSTANCE_CUSTOM.rgb);
	v_colour = ground * mix(vec3(0.62, 0.66, 0.52), mix(vec3(1.2, 1.28, 0.92), vec3(1.85, 1.6, 1.1), dry), up) * (0.78 + 0.45 * fract(own * 7.7));
	// The same changes as in terrain.gdshader, so that both are one meadow.
	v_colour *= meadow_patches(globe.xy + root.xz * vec2(globe.z, -globe.w));
	v_up = up;
}

void fragment() {
	// Both sides of a blade are lit from above.
	if (!FRONT_FACING) NORMAL = -NORMAL;
	ALBEDO = v_colour;
	ROUGHNESS = 0.75;
	SPECULAR = 0.25 * v_up;
	// At the bottom the blades shade each other.
	AO = mix(0.6, 1.0, v_up);
	AO_LIGHT_AFFECT = 0.5;
	BACKLIGHT = v_colour * vec3(0.8, 0.9, 0.35) * v_up;
}
