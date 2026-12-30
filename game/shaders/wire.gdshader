// Overhead wires. They are thinner than a pixel from a few metres on, so they are widened to one and get paler instead.
shader_type spatial;
render_mode cull_back;

global uniform vec4 lod_eye;
varying float v_share;

void vertex() {
	// The real radius is in UV2.x, and the mesh is a line without any.
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float pixel = distance(world, lod_eye.xyz) / (PROJECTION_MATRIX[1][1] * VIEWPORT_SIZE.y * 0.5) * 0.5;
	pixel = abs(pixel) * 1.1;
	float radius = max(UV2.x, pixel);
	v_share = clamp(UV2.x / radius, 0.0, 1.0);
	VERTEX += NORMAL * radius;
}

void fragment() {
	ALBEDO = mix(vec3(0.05, 0.055, 0.05), vec3(0.16, 0.13, 0.1), step(0.0, NORMAL.y) * 0.4);
	METALLIC = 0.4;
	ROUGHNESS = 0.55;
	ALPHA = clamp(v_share * 1.6 + 0.12, 0.0, 1.0);
}
