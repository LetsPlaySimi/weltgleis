shader_type sky;
// A photographed sky. The picture also has the sun in it, a few pixels that are thousands of times brighter than the rest. That light comes
// from the sun of the game already, with shadows. In the light that the sky throws on everything it would be there a second time, from all
// sides and without any shadow, and make the shade three times too bright and grey.

uniform sampler2D panorama : source_color, filter_linear, hint_default_black;
// The brightest that the sky may be where it lights the world. White clouds beside the sun are about as bright.
uniform float brightest = 8.0;
uniform float bounced = 0.0;
// What is below the horizon where things mirror the sky: the photograph goes on there with more haze. Black keeps the photograph.
uniform vec3 ground = vec3(0.0);

void sky() {
	COLOR = textureLod(panorama, SKY_COORDS, 0.0).rgb;
	if (AT_CUBEMAP_PASS) {
		COLOR = min(COLOR, vec3(brightest));
		// Shade is not as blue as the sky, because ground and walls throw warm light back into it, which the engine does not know.
		COLOR = mix(COLOR, vec3(1.06, 1.0, 0.9) * dot(COLOR, vec3(0.3, 0.6, 0.1)), bounced);
		if (ground.g > 0.0) COLOR = mix(COLOR, ground, smoothstep(0.015, -0.03, EYEDIR.y));
	}
}
