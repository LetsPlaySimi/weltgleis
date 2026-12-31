// Moves the smoke, dust, sparks and leaves of a train. One of these serves the whole train: each particle picks one of the places where they
// come from. All places are those of the route, so that the particles stay where they are when the train goes on. See TrainParticles.cs.
shader_type particles;

// Where they start, and how much comes from there, from 0 to 1.
uniform vec4 places[48];
uniform int count = 0;
// Of the train.
uniform vec3 train = vec3(0.0);
// Share of the speed of the train that a particle starts with, and what is added to it: a push upwards and one in any direction.
uniform float dragged = 0.0;
uniform vec3 push = vec3(0.0);
uniform float scattered = 0.5;
// Half the size of the box in which they start: across, up and along.
uniform vec3 room = vec3(0.1);
uniform vec3 wind = vec3(0.8, 0.0, 0.5);
uniform float gravity = 0.0;
// How fast the air takes a particle along, for each second.
uniform float drag = 1.5;
uniform float size = 0.4;
uniform float growth = 1.0; // m/s
uniform bool tumbles = false;
uniform bool stretched = false; // along its way, for sparks
uniform float ground = 0.0; // m below the start where it stays, or 0

float hash(uint n) {
	n = (n << 13u) ^ n;
	n = n * (n * n * 15731u + 789221u) + 1376312589u;
	return float(n & 0x7fffffffu) / float(0x7fffffff);
}

vec3 thrown(uint seed) {
	return vec3(hash(seed + 11u), hash(seed + 23u), hash(seed + 37u)) * 2.0 - 1.0;
}

mat3 turned(vec3 angles) {
	vec3 c = cos(angles), s = sin(angles);
	return mat3(vec3(c.y, 0.0, -s.y), vec3(0.0, 1.0, 0.0), vec3(s.y, 0.0, c.y)) * mat3(vec3(1.0, 0.0, 0.0), vec3(0.0, c.x, s.x), vec3(0.0, -s.x, c.x));
}

void start() {
	// Another throw each time that it starts.
	uint seed = NUMBER * 7919u + RANDOM_SEED + uint(TIME * 977.0);
	vec4 place = places[int(hash(seed) * float(count)) % max(count, 1)];
	if (count == 0 || hash(seed + 5u) >= place.w) {
		ACTIVE = false;
		TRANSFORM = mat4(0.0);
	} else {
		vec3 ahead = length(train) > 0.1 ? normalize(train) : vec3(0.0, 0.0, -1.0);
		vec3 aside = normalize(cross(ahead, vec3(0.0, 1.0, 0.0)));
		vec3 r = thrown(seed + 101u);
		// Not all at the same moment, or a fast train would leave single clouds.
		vec3 at = place.xyz + (aside * r.x * room.x + vec3(0.0, r.y * room.y, 0.0) + ahead * r.z * room.z) - train * hash(seed + 7u) * DELTA;
		VELOCITY = train * dragged + push * (0.7 + 0.6 * hash(seed + 41u)) + thrown(seed + 211u) * scattered;
		// Its own number, its age from 0 to 1, how much came from there, the height where it started
		CUSTOM = vec4(hash(seed + 3u), 0.0, place.w, at.y);
		TRANSFORM = mat4(vec4(size, 0.0, 0.0, 0.0), vec4(0.0, size, 0.0, 0.0), vec4(0.0, 0.0, size, 0.0), vec4(at, 1.0));
	}
}

void process() {
	CUSTOM.y += DELTA / LIFETIME;
	if (CUSTOM.y > 1.0) ACTIVE = false;
	vec3 at = TRANSFORM[3].xyz;
	bool lies = ground > 0.0 && at.y <= CUSTOM.w - ground;
	if (lies) {
		VELOCITY *= exp(-8.0 * DELTA);
	} else {
		float gust = sin(TIME * 1.7 + CUSTOM.x * 40.0);
		VELOCITY += (wind * (1.0 + 0.5 * gust) - VELOCITY) * (1.0 - exp(-drag * DELTA));
		VELOCITY.y -= gravity * DELTA;
	}
	float now = size * (0.6 + 0.8 * CUSTOM.x) + growth * CUSTOM.y * LIFETIME;
	mat3 basis = mat3(1.0) * now;
	if (tumbles) basis = turned(vec3(CUSTOM.x * 40.0 + (lies ? 0.0 : CUSTOM.y * LIFETIME * 5.0), CUSTOM.x * 90.0, 0.0)) * now;
	if (stretched) {
		// The card turns to the eye in spark.gdshader, here it only gets its direction and length.
		vec3 along = VELOCITY + vec3(0.0, 0.0001, 0.0);
		basis = mat3(vec3(size, 0.0, 0.0), along * 0.012 + normalize(along) * size, vec3(0.0, 0.0, size));
	}
	TRANSFORM = mat4(vec4(basis[0], 0.0), vec4(basis[1], 0.0), vec4(basis[2], 0.0), TRANSFORM[3]);
}
