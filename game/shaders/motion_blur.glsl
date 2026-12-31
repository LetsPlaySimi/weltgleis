#[compute]
#version 450
// Blurs what moves across the screen, along its way since the last picture. What moves with the camera, as the cab does, has no way
// and stays sharp, and it does not run into what is behind it either. See MotionBlur.cs.

layout(local_size_x = 8, local_size_y = 8, local_size_z = 1) in;

layout(set = 0, binding = 0) uniform sampler2D picture;
layout(set = 0, binding = 1) uniform sampler2D ways;   // to the place in the last picture, as a share of the screen
layout(set = 0, binding = 2) uniform sampler2D depths;
layout(rgba16f, set = 0, binding = 3) uniform restrict writeonly image2D target;

layout(push_constant, std430) uniform Params {
	// From the eye now to the eye in the last picture, by rows.
	vec4 row_x, row_y, row_z;
	vec2 slopes;    // half the width and the height of the view at a distance of 1 m
	float near, far;
	vec2 pixel;
	float strength;
	float steps;    // 0 only copies
} p;

const float LONGEST = 0.045; // share of the screen

vec2 way_at(vec2 uv) {
	vec2 way = textureLod(ways, uv, 0.0).xy;
	// The engine leaves out what has not moved by itself, and the sky. There it is only the camera that has moved.
	if (way.x > -0.99) return way;
	float depth = textureLod(depths, uv, 0.0).r;
	float away = p.near * p.far / (p.near + depth * (p.far - p.near));
	vec4 place = vec4((uv.x * 2.0 - 1.0) * p.slopes.x * away, (1.0 - uv.y * 2.0) * p.slopes.y * away, -away, 1.0);
	vec3 before = vec3(dot(p.row_x, place), dot(p.row_y, place), dot(p.row_z, place));
	if (before.z > -0.01) return vec2(0.0);
	vec2 at = before.xy / (-before.z * p.slopes);
	return vec2(at.x * 0.5 + 0.5, 0.5 - at.y * 0.5) - uv;
}

void main() {
	ivec2 id = ivec2(gl_GlobalInvocationID.xy);
	vec2 uv = (vec2(id) + 0.5) * p.pixel;
	if (uv.x >= 1.0 || uv.y >= 1.0) return;
	vec4 own = textureLod(picture, uv, 0.0);
	if (p.steps < 1.0) {
		imageStore(target, id, own);
		return;
	}
	vec2 way = way_at(uv) * p.strength;
	float size = length(way);
	if (size > LONGEST) way *= LONGEST / size;
	size = min(size, LONGEST);
	if (length(way / p.pixel) < 0.7) {
		imageStore(target, id, own);
		return;
	}
	// A different start for each pixel, so that few steps give grain and not stripes.
	float start = fract(52.9829189 * fract(dot(vec2(id), vec2(0.06711056, 0.00583715))));
	vec4 sum = own;
	float weights = 1.0;
	for (float i = 0.0; i < p.steps; i++) {
		vec2 at = uv + way * ((i + start) / p.steps - 0.5);
		if (any(lessThan(at, vec2(0.0))) || any(greaterThan(at, vec2(1.0)))) continue;
		float weight = smoothstep(0.05, 0.4, length(way_at(at)) * p.strength / size);
		// Without this a single glint of the sun would become a bright line.
		vec4 there = min(textureLod(picture, at, 0.0), vec4(16.0));
		sum += there * weight;
		weights += weight;
	}
	imageStore(target, id, sum / weights);
}
