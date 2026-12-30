shader_type spatial;
render_mode unshaded;

// The screen of a cab. From the driver's seat it is much smaller than its picture, and its thin lines would flicker and
// break. A picture that changes all the time has no smaller versions of itself, so each pixel is the mean of what it covers.
uniform sampler2D picture : source_color, filter_linear;

const int STEPS = 5;

void fragment() {
	vec2 across = dFdx(UV), down = dFdy(UV);
	vec3 sum = vec3(0.0);
	for (int i = 0; i < STEPS; i++) {
		for (int j = 0; j < STEPS; j++) {
			vec2 at = (vec2(float(i), float(j)) + 0.5) / float(STEPS) - 0.5;
			sum += textureLod(picture, UV + across * at.x + down * at.y, 0.0).rgb;
		}
	}
	ALBEDO = sum / float(STEPS * STEPS);
}
