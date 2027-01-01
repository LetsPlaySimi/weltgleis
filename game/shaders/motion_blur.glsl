#[compute]
#version 450
// The second step of the motion blur: mixes every pixel of the landscape with those along its way. The train is neither changed nor does
// it run into the landscape. See MotionBlur.cs.

layout(local_size_x = 8, local_size_y = 8, local_size_z = 1) in;

layout(set = 0, binding = 0) uniform sampler2D picture;
layout(set = 0, binding = 1) uniform sampler2D ways;    // from motion_blur_ways.glsl
layout(rgba16f, set = 0, binding = 2) uniform restrict writeonly image2D target; // a: 0 where the picture stays as it is

const float STEPS = 8.0;

void main() {
	ivec2 id = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(target);
	if (any(greaterThanEqual(id, size))) return;
	vec3 own = texelFetch(ways, id, 0).xyz;
	float pixels = length(own.xy * vec2(size));
	if (own.z > 0.0 || pixels < 0.4) {
		imageStore(target, id, vec4(0.0));
		return;
	}
	vec2 uv = (vec2(id) + 0.5) / vec2(size);
	// A different start for each pixel, so that few steps give grain and not stripes.
	float start = fract(52.9829189 * fract(dot(vec2(id), vec2(0.06711056, 0.00583715))));
	vec3 sum = texelFetch(picture, id, 0).rgb;
	float weights = 1.0;
	for (float i = 0.0; i < STEPS; i++) {
		vec2 at = uv + own.xy * ((i + start) / STEPS - 0.5);
		if (any(lessThan(at, vec2(0.0))) || any(greaterThan(at, vec2(1.0)))) continue;
		vec3 there = textureLod(ways, at, 0.0).xyz;
		// Mixed from the same four pixels as the colour, so it is above 0 as soon as one of them belongs to the train.
		if (there.z > 0.0) continue;
		// What hardly moves, far behind, does not run into what is close.
		float weight = smoothstep(0.05, 0.4, length(there.xy * vec2(size)) / pixels);
		// Without this a single glint of the sun would become a bright line.
		sum += min(textureLod(picture, at, 0.0).rgb, vec3(16.0)) * weight;
		weights += weight;
	}
	imageStore(target, id, vec4(sum / weights, 1.0));
}
