// Dry leaves and bits of grass that a train whirls up.
shader_type spatial;
render_mode cull_disabled, shadows_disabled;

varying vec4 v_own;

void vertex() {
	v_own = INSTANCE_CUSTOM;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	// Broad in the middle, pointed at both ends.
	float width = (1.0 - p.y * p.y) * (0.35 + 0.3 * fract(v_own.x * 7.0));
	if (abs(p.x) > width || v_own.y > 0.97) discard;
	vec3 brown = mix(vec3(0.14, 0.075, 0.03), vec3(0.3, 0.19, 0.06), fract(v_own.x * 13.0));
	ALBEDO = mix(brown, vec3(0.1, 0.13, 0.035), step(0.65, fract(v_own.x * 29.0))) * (1.0 - 0.4 * smoothstep(0.1, 0.0, abs(p.x)));
	BACKLIGHT = ALBEDO * 0.8;
	ROUGHNESS = 0.75;
	SPECULAR = 0.2;
}
