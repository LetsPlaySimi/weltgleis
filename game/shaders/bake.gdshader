// Only for --bake-trees: writes the colour without light, or the normal as seen from the camera.
shader_type spatial;
render_mode unshaded, cull_disabled;
#include "weathering.gdshaderinc"

uniform bool normals = false;
uniform bool leaves = false;
uniform bool dark_foot = false;
uniform sampler2D twigs : source_color, filter_linear_mipmap, repeat_disable;

varying vec3 v_normal;

void vertex() {
	v_normal = (MODELVIEW_MATRIX * vec4(NORMAL, 0.0)).xyz;
}

vec3 to_linear(vec3 c) {
	return mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, lessThan(c, vec3(0.04045)));
}

void fragment() {
	vec3 colour;
	if (leaves) {
		vec4 pixel = texture(twigs, UV);
		if (pixel.a < 0.45) discard;
		colour = mix(vec3(dot(pixel.rgb, vec3(0.3, 0.6, 0.1))), pixel.rgb, 0.78) * vec3(0.92, 0.96, 1.05) * mix(vec3(1.0), vec3(1.1, 1.02, 0.85), 0.4 * COLOR.g) * (0.42 + 0.42 * COLOR.r) * (0.6 + 0.4 * COLOR.r);
	} else {
		// The foot of the trunk is dark, as in surface.gdshaderinc.
		colour = to_linear(COLOR.rgb) * vec3(0.5, 0.49, 0.47) * (0.55 + 0.6 * texture(noise, UV).g) * (dark_foot ? mix(0.25, 1.0, smoothstep(0.3, 2.4, UV2.x)) : 1.0);
	}
	// What is written here is not converted, so the normals have to be undone first.
	ALBEDO = normals ? to_linear(normalize(v_normal) * 0.5 + 0.5) : colour;
}
