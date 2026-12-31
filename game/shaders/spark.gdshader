// A glowing splinter of steel or an arc at the wire: a thin card along its way that turns to the eye.
shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded, shadows_disabled;

uniform vec4 tint : source_color = vec4(1.0, 0.6, 0.25, 1.0);
uniform float energy = 12.0;

varying vec4 v_own;

void vertex() {
	v_own = INSTANCE_CUSTOM;
	vec3 along = MODEL_MATRIX[1].xyz;
	vec3 to_eye = CAMERA_POSITION_WORLD - MODEL_MATRIX[3].xyz;
	vec3 aside = normalize(cross(along, to_eye)) * max(length(MODEL_MATRIX[0].xyz) * 0.12, 0.0007 * length(to_eye));
	vec3 world = MODEL_MATRIX[3].xyz + aside * VERTEX.x + along * VERTEX.y;
	VERTEX = (inverse(MODEL_MATRIX) * vec4(world, 1.0)).xyz;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float shape = (1.0 - smoothstep(0.2, 1.0, abs(p.x))) * (1.0 - smoothstep(0.3, 1.0, abs(p.y)));
	float cools = 1.0 - v_own.y;
	ALBEDO = mix(tint.rgb * vec3(1.0, 0.45, 0.2), tint.rgb, cools) * energy * cools * cools;
	ALPHA = shape;
}
