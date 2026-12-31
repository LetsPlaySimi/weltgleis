// A puff of smoke or dust: a soft card that faces the eye, with holes from noise that open as it gets older.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, specular_disabled, shadows_disabled;

uniform vec4 tint : source_color = vec4(0.2, 0.2, 0.2, 0.5);
uniform sampler2D noise : repeat_enable, filter_linear_mipmap;
uniform sampler2D depths : hint_depth_texture, filter_nearest;

varying vec4 v_own;

void vertex() {
	v_own = INSTANCE_CUSTOM;
	float size = length(MODEL_MATRIX[0].xyz);
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(vec4(INV_VIEW_MATRIX[0].xyz * size, 0.0), vec4(INV_VIEW_MATRIX[1].xyz * size, 0.0), vec4(INV_VIEW_MATRIX[2].xyz * size, 0.0), MODEL_MATRIX[3]);
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	if (r > 1.0) discard;
	float turn = v_own.x * TAU + v_own.y * (v_own.x - 0.5) * 2.0;
	vec2 q = mat2(vec2(cos(turn), sin(turn)), vec2(-sin(turn), cos(turn))) * p;
	float cloud = texture(noise, q * 0.16 + v_own.xx * vec2(3.7, 9.1)).r * 0.65 + texture(noise, q * 0.42 + v_own.x * 5.0).g * 0.35;
	float shape = (1.0 - smoothstep(0.25, 1.0, r)) * smoothstep(0.15 + 0.35 * v_own.y, 0.75 + 0.2 * v_own.y, cloud + 0.25 * (1.0 - r));
	// Fades in fast and out slowly, and never ends in a hard line on the ground or in front of the eye.
	float age = smoothstep(0.0, 0.06, v_own.y) * pow(1.0 - v_own.y, 1.6);
	float depth = texture(depths, SCREEN_UV).r;
	vec4 behind = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
	float soft = clamp((VERTEX.z - behind.z / behind.w) / 0.25, 0.0, 1.0) * smoothstep(0.3, 2.5, -VERTEX.z);
	ALBEDO = tint.rgb * (0.8 + 0.4 * cloud);
	// Round towards the light.
	NORMAL = normalize(vec3(p.x, -p.y, sqrt(max(1.0 - r * r, 0.05)) + 0.4));
	BACKLIGHT = tint.rgb * 0.6;
	ROUGHNESS = 1.0;
	ALPHA = tint.a * shape * age * soft * (0.35 + 0.65 * v_own.z);
}
