shader_type spatial;
render_mode unshaded;

// A destination sign on the outside of a vehicle. Like the screens in the cab, each pixel is the mean of what it covers, or the
// letters would flicker from afar.
uniform sampler2D picture : source_color, filter_linear;
// Lights in both directions if every pixel of the picture is a light of its own, or 0.
uniform vec2 dots = vec2(0.0);

const int STEPS = 5;
// Radius of a light as a share of the way to the next one, and how much brighter it is than its picture, because of the dark around it.
const float LIGHT = 0.42, GAIN = 1.5;

vec3 light_at(vec2 uv) {
	if (dots.x <= 0.0) return textureLod(picture, uv, 0.0).rgb;
	vec2 cell = uv * dots;
	float inside = 1.0 - smoothstep(LIGHT - 0.08, LIGHT + 0.08, length(fract(cell) - 0.5));
	return textureLod(picture, (floor(cell) + 0.5) / dots, 0.0).rgb * inside * GAIN;
}

void fragment() {
	vec2 across = dFdx(UV), down = dFdy(UV);
	vec3 sum = vec3(0.0);
	for (int i = 0; i < STEPS; i++) {
		for (int j = 0; j < STEPS; j++) {
			vec2 at = (vec2(float(i), float(j)) + 0.5) / float(STEPS) - 0.5;
			sum += light_at(clamp(UV + across * at.x + down * at.y, vec2(0.0), vec2(1.0)));
		}
	}
	ALBEDO = sum / float(STEPS * STEPS);
}
