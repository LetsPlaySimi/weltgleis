#[versions]

one = "";
many = "#define MANY";

#[compute]
#version 450
// The first step of the motion blur: for every pixel the way that the landscape passes by, and whether anything of the train is in it.
// Both follow from the place that the pixel shows, so that no single picture can get out of step. See MotionBlur.cs.

#VERSION_DEFINES

layout(local_size_x = 8, local_size_y = 8, local_size_z = 1) in;

#ifdef MANY
layout(set = 0, binding = 0) uniform sampler2DMS depths;
#else
layout(set = 0, binding = 0) uniform sampler2D depths;
#endif
layout(rgba16f, set = 0, binding = 1) uniform restrict writeonly image2D ways; // xy: the way as a share of the screen, z: 1 for the train

// A box around a vehicle.
struct Vehicle {
	vec4 x, y, z;   // from the eye to the vehicle, by rows
	vec4 middle;
	vec4 half_size;
};
layout(std430, set = 0, binding = 2) restrict readonly buffer Train { Vehicle vehicles[]; } train;

layout(push_constant, std430) uniform Params {
	vec2 slopes;    // half the width and the height of the view at a distance of 1 m
	vec2 deep;      // from the projection of the engine, for the way from the depth to m
	vec3 ride;      // m that the train takes the eye along while the shutter is open, as the eye sees it
	float longest;  // share of the width of the picture
	int count;      // of vehicles
	int samples;
	int none_1, none_2;
} p;

vec3 place_at(vec2 uv, float depth) {
	float away = p.deep.y / (depth + p.deep.x);
	return vec3((uv.x * 2.0 - 1.0) * p.slopes.x * away, (1.0 - uv.y * 2.0) * p.slopes.y * away, -away);
}

bool on_train(vec3 place) {
	vec4 at = vec4(place, 1.0);
	for (int i = 0; i < p.count; i++) {
		vec3 inside = abs(vec3(dot(train.vehicles[i].x, at), dot(train.vehicles[i].y, at), dot(train.vehicles[i].z, at)) - train.vehicles[i].middle.xyz);
		if (all(lessThan(inside, train.vehicles[i].half_size.xyz))) return true;
	}
	return false;
}

void main() {
	ivec2 id = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(ways);
	if (any(greaterThanEqual(id, size))) return;
	vec2 uv = (vec2(id) + 0.5) / vec2(size);
	float depth = texelFetch(depths, id, 0).r;
	// One sample of the train is enough: its edges and its thinnest parts stay as they are as well.
	bool own = depth > 0.0 && on_train(place_at(uv, depth));
#ifdef MANY
	for (int i = 1; i < p.samples && !own; i++) {
		float other = texelFetch(depths, id, i).r;
		own = other > 0.0 && on_train(place_at(uv, other));
	}
#endif
	if (own) {
		imageStore(ways, id, vec4(0.0, 0.0, 1.0, 0.0));
		return;
	}
	vec3 place = place_at(uv, depth);
	vec3 before = place + p.ride;
	vec2 way = vec2(0.0);
	if (before.z < -0.1) {
		vec2 at = before.xy / (-before.z * p.slopes);
		way = vec2(at.x * 0.5 + 0.5, 0.5 - at.y * 0.5) - uv;
		// As long upwards as to the side.
		float length_now = length(way * vec2(1.0, float(size.y) / float(size.x)));
		if (length_now > p.longest) way *= p.longest / length_now;
	}
	imageStore(ways, id, vec4(way, 0.0, 0.0));
}
