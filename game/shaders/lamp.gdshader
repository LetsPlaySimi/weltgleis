// A lit lens: a field of small cells that are brightest in the middle, as in a real signal. The card is a square with U and V from
// 0 to 1. Without light and fog, so that a signal can be read in every weather.
shader_type spatial;
render_mode unshaded, fog_disabled, cull_back;

uniform vec4 tint : source_color = vec4(1.0, 0.0, 0.0, 1.0);

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	if (r > 1.0) discard;
	// From afar the cells are smaller than a pixel and only their average is left.
	vec2 cell = fract(p * 6.0) * 2.0 - 1.0;
	float seen = 1.0 - smoothstep(0.15, 0.6, fwidth(p.x) * 6.0);
	float dots = mix(0.72, 0.45 + 0.75 * (1.0 - smoothstep(0.25, 1.05, length(cell))), seen);
	float core = exp(-3.0 * r * r);
	float rim = 1.0 - 0.45 * smoothstep(0.75, 1.0, r);
	// The filament shines through in the middle, where the colour gets lighter.
	ALBEDO = tint.rgb * dots * rim * (0.75 + 0.6 * core) + vec3(0.12) * core * dots * dot(tint.rgb, vec3(0.3, 0.6, 0.1));
}
