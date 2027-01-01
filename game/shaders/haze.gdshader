// Hot air above an exhaust: a card along the way of the air that turns to the eye and shifts a little what is behind it. It is drawn before
// everything else that is transparent, because the picture that it reads has neither wires nor glass in it yet. See HeatHaze.cs.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded, shadows_disabled, fog_disabled, skip_vertex_transform;

uniform sampler2D noise : repeat_enable, filter_linear_mipmap;
uniform sampler2D screen : hint_screen_texture, repeat_disable, filter_linear;
uniform sampler2D depths : hint_depth_texture, repeat_disable, filter_nearest;
// From 0 to 1.
uniform float strength = 0.0;
// m that the air has moved along the card.
uniform float risen = 0.0;
// m by which the strongest shifts what is behind it, and by eye as everything here.
uniform float shift = 0.3;
// m from the eye: not in front of it, and nothing to see from far away.
uniform vec4 reach = vec4(3.0, 8.0, 70.0, 140.0);

varying float v_length;
varying float v_half;
varying float v_seen;

// Smooth cells of some decimetres, without the grain of the noise and without what would shift everything to one side.
vec2 cells(vec2 at) {
	return textureLod(noise, at, 4.0).rg - textureLod(noise, at, 6.0).rg;
}

void vertex() {
	vec3 foot = MODEL_MATRIX[3].xyz;
	vec3 along = MODEL_MATRIX[1].xyz;
	vec3 to_eye = CAMERA_POSITION_WORLD - foot;
	float far = length(to_eye);
	vec3 aside = cross(along / length(along), to_eye / far);
	v_length = length(along);
	v_half = 0.35 + 0.5 * VERTEX.y;
	// From above there is only the edge of the card.
	v_seen = strength * smoothstep(0.15, 0.5, length(aside)) * smoothstep(reach.x, reach.y, far) * (1.0 - smoothstep(reach.z, reach.w, far));
	VERTEX = (VIEW_MATRIX * vec4(foot + along * VERTEX.y + normalize(aside + vec3(0.0, 0.0, 1e-5)) * VERTEX.x * 2.0 * v_half, 1.0)).xyz;
	NORMAL = vec3(0.0, 0.0, 1.0);
}

void fragment() {
	float x = UV.x * 2.0 - 1.0;
	float y = 1.0 - UV.y;
	float mask = (1.0 - smoothstep(0.2, 1.0, abs(x))) * smoothstep(0.0, 0.12, y) * (1.0 - smoothstep(0.3, 1.0, y));
	vec2 at = vec2(x * v_half, y * v_length);
	// Smaller cells rise faster.
	vec2 moved = cells(vec2(at.x, at.y - risen) * 0.25) + 0.6 * cells(vec2(at.x + 0.7, at.y - 1.5 * risen) * 0.5).yx;
	vec2 by = moved * shift * mask * v_seen * 0.5 * vec2(PROJECTION_MATRIX[0][0], abs(PROJECTION_MATRIX[1][1])) / max(-VERTEX.z, 0.1);
	vec2 from = clamp(SCREEN_UV + by, vec2(0.0), vec2(1.0));
	// Never what stands in front of the hot air.
	vec4 there = INV_PROJECTION_MATRIX * vec4(from * 2.0 - 1.0, texture(depths, from).r, 1.0);
	if (there.z / there.w > VERTEX.z) from = SCREEN_UV;
	ALBEDO = texture(screen, from).rgb;
	ALPHA = clamp(mask * v_seen * 8.0, 0.0, 1.0);
}
