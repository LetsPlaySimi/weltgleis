#[compute]
#version 450
// Blurs what moves across the screen, along the way that it takes while the shutter is open. What the player does to the view counts
// less. What moves with the camera, as the cab does, has no way and stays sharp, and it does not run into what is behind it either.
// See MotionBlur.cs, and Shutter.cs for the numbers.

layout(local_size_x = 8, local_size_y = 8, local_size_z = 1) in;

layout(set = 0, binding = 0) uniform sampler2D picture;
layout(set = 0, binding = 1) uniform sampler2D ways;   // to the place in the last picture, as a share of the screen
layout(set = 0, binding = 2) uniform sampler2D depths;
layout(rgba16f, set = 0, binding = 3) uniform restrict writeonly image2D target;

layout(push_constant, std430) uniform Params {
	// From the eye now to the eye in the last picture, by rows.
	vec4 row_x, row_y, row_z;
	// The same if the train stood still, so that only the player has moved the eye.
	vec4 turn_x, turn_y, turn_z;
	vec2 slopes;    // half the width and the height of the view at a distance of 1 m
	vec2 deep;      // from the projection of the engine, for the way from the depth to m
	float share;    // of the way since the last picture that belongs to the time in which the shutter is open
	float longest, longest_turn; // shares of the width of the picture
	float turning;  // how much of what the player does counts, 0 only copies the picture
} p;

const float STEPS = 12.0;

vec2 pixel;
vec2 even;              // makes a way upwards as long as the same one to the side

vec2 limited(vec2 way, float longest) {
	float size = length(way * even);
	return size > longest ? way * longest / size : way;
}

// The way of a place that the eye sees, if the eye has moved in this way.
vec2 seen_from(vec2 uv, vec4 place, vec4 x, vec4 y, vec4 z) {
	vec3 before = vec3(dot(x, place), dot(y, place), dot(z, place));
	if (before.z > -0.01) return vec2(0.0);
	vec2 at = before.xy / (-before.z * p.slopes);
	return vec2(at.x * 0.5 + 0.5, 0.5 - at.y * 0.5) - uv;
}

vec2 way_at(vec2 uv) {
	float depth = textureLod(depths, uv, 0.0).r;
	float away = p.deep.y / (depth + p.deep.x);
	vec4 place = vec4((uv.x * 2.0 - 1.0) * p.slopes.x * away, (1.0 - uv.y * 2.0) * p.slopes.y * away, -away, 1.0);
	vec2 way = textureLod(ways, uv, 0.0).xy;
	// The engine says nothing about the sky, where the depth is 0. There it is only the camera that has moved.
	if (depth == 0.0 || way.x < -0.99) way = seen_from(uv, place, p.row_x, p.row_y, p.row_z);
	vec2 turn = seen_from(uv, place, p.turn_x, p.turn_y, p.turn_z);
	return limited((way - turn) * p.share, p.longest) + limited(turn * p.share * p.turning, p.longest_turn);
}

void main() {
	ivec2 id = ivec2(gl_GlobalInvocationID.xy);
	pixel = 1.0 / vec2(textureSize(picture, 0));
	even = vec2(1.0, pixel.x / pixel.y);
	vec2 uv = (vec2(id) + 0.5) * pixel;
	if (uv.x >= 1.0 || uv.y >= 1.0) return;
	vec4 own = textureLod(picture, uv, 0.0);
	if (p.turning == 0.0) {
		imageStore(target, id, own);
		return;
	}
	vec2 way = way_at(uv);
	float size = length(way * even);
	if (size < 0.7 * pixel.x) {
		imageStore(target, id, own);
		return;
	}
	// A different start for each pixel, so that few steps give grain and not stripes.
	float start = fract(52.9829189 * fract(dot(vec2(id), vec2(0.06711056, 0.00583715))));
	vec4 sum = own;
	float weights = 1.0;
	for (float i = 0.0; i < STEPS; i++) {
		vec2 at = uv + way * ((i + start) / STEPS - 0.5);
		if (any(lessThan(at, vec2(0.0))) || any(greaterThan(at, vec2(1.0)))) continue;
		float weight = smoothstep(0.05, 0.4, length(way_at(at) * even) / size);
		// Without this a single glint of the sun would become a bright line.
		vec4 there = min(textureLod(picture, at, 0.0), vec4(16.0));
		sum += there * weight;
		weights += weight;
	}
	imageStore(target, id, sum / weights);
}
