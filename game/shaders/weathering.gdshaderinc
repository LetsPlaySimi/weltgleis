// What all materials share: the textures, the noise, the layer of dirt and rust, and how one level of detail fades into
// the next. See docs/models.md.

uniform sampler2DArray colours : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
// Red and green are the normal, blue is the roughness. Linear.
uniform sampler2DArray surfaces : repeat_enable, filter_linear_mipmap_anisotropic;
// Red are clouds, green patches, blue cracks and alpha grain. Every value is equally common.
uniform sampler2D noise : repeat_enable, filter_linear_mipmap;

// Where the eye is, in the shadows as well. W is larger than 1 if a lower quality wants simple models sooner.
global uniform vec4 lod_eye;
// The distances between which this level of detail is seen. The second is 0 if it is never too far.
uniform vec2 lod_band = vec2(0.0);

// The layers of the texture stacks, in the order of Materials.cs.
const int BALLAST = 0, CONCRETE = 1, RUST = 2, RUST_DARK = 3, ASPHALT = 4, WOOD = 5, BARK_ROUGH = 6, BARK_SMOOTH = 7, GRASS = 8, ZINC = 9, PAINT = 10, TURF = 11, SOIL = 12, LITTER = 13;

const vec3 SOOT = vec3(0.035, 0.031, 0.027);
const vec3 BRAKE_DUST = vec3(0.115, 0.058, 0.032);
const vec3 MOSS = vec3(0.055, 0.075, 0.018);

// ---- Levels of detail

// How far one level is faded into the next, as a share of the distance.
const float FADE = 0.14;

float lod_distance(vec3 world) {
	return distance(world, lod_eye.xyz) * lod_eye.w;
}

// True where nothing of this level can be seen.
bool lod_hidden(float away) {
	return away < lod_band.x * (1.0 - FADE) || (lod_band.y > 0.0 && away > lod_band.y);
}

// Both levels use the same pattern of dots, and each has those that the other leaves out.
bool lod_dropped(float away, vec2 pixel) {
	float dots = fract(52.9829189 * fract(dot(floor(pixel), vec2(0.06711056, 0.00583715))));
	if (lod_band.x > 0.0 && dots >= (away / lod_band.x - (1.0 - FADE)) / FADE) return true;
	return lod_band.y > 0.0 && dots < (away / lod_band.y - (1.0 - FADE)) / FADE;
}

// ---- Textures

struct Surface {
	vec3 colour;
	vec2 slope; // of the normal, along U and V
	float roughness;
	float metallic;
};

Surface take(int layer, vec2 uv) {
	vec3 s = texture(surfaces, vec3(uv, float(layer))).rgb;
	return Surface(texture(colours, vec3(uv, float(layer))).rgb, s.rg * 2.0 - 1.0, s.b, 0.0);
}

// The texture twice, in places that the noise chooses, so that the eye finds no repetition.
Surface take_varied(int layer, vec2 uv, float which) {
	float k = which * 8.0;
	float i = floor(k);
	vec2 a = sin(vec2(3.0, 7.0) * i);
	vec2 b = sin(vec2(3.0, 7.0) * (i + 1.0));
	vec2 dx = dFdx(uv), dy = dFdy(uv);
	vec3 ca = textureGrad(colours, vec3(uv + a, float(layer)), dx, dy).rgb;
	vec3 cb = textureGrad(colours, vec3(uv + b, float(layer)), dx, dy).rgb;
	vec3 sa = textureGrad(surfaces, vec3(uv + a, float(layer)), dx, dy).rgb;
	vec3 sb = textureGrad(surfaces, vec3(uv + b, float(layer)), dx, dy).rgb;
	// Stones stay whole: the brighter one wins, and the two are hardly mixed.
	float t = smoothstep(0.42, 0.58, fract(k) + 0.45 * dot(cb - ca, vec3(1.0)));
	vec3 s = mix(sa, sb, t);
	return Surface(mix(ca, cb, t), s.rg * 2.0 - 1.0, s.b, 0.0);
}

// Turns a slope along U and V into a normal, without tangents in the mesh.
vec3 bend(vec3 normal, vec3 position, vec2 uv, vec2 slope) {
	vec3 px = dFdx(position), py = dFdy(position);
	vec2 tx = dFdx(uv), ty = dFdy(uv);
	vec3 across_x = cross(py, normal), across_y = cross(normal, px);
	vec3 t = across_x * tx.x + across_y * ty.x;
	vec3 b = across_x * tx.y + across_y * ty.y;
	float size = max(dot(t, t), dot(b, b));
	if (size < 1e-20) return normal;
	float scale = inversesqrt(size);
	return normalize(normal + (t * slope.x + b * slope.y) * scale);
}

#ifdef WILD
// What the ground is like at a place, for the landscape and for the grass on it, so that both agree.
struct Wild {
	vec3 colour; // on average
	float grows; // how much of it is covered with plants
	float field; // 1 on a field
	float wood;  // 1 below trees
	float high;  // how high the plants are, compared with what usually grows there
	vec2 rows;   // across and along the rows of a field, in metres
};

float chance_of(vec2 p) {
	return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

// BASE is the linear colour that the map gives the ground, see SceneryMesh.cs, and PLACE is in metres on the globe.
Wild wild_ground(vec3 base, vec2 place) {
	Wild w;
	// The colours of the map tell fields, woods and bare places apart.
	w.field = smoothstep(0.105, 0.14, base.r) * smoothstep(2.9, 3.4, base.r / max(base.b, 0.001));
	w.wood = smoothstep(0.062, 0.042, base.g);
	float green = smoothstep(-0.012, 0.025, base.g - base.r);
	// Brown that is no field is a bank: something grows there all the same.
	float bank = (1.0 - w.field) * (1.0 - green) * smoothstep(2.0, 2.7, base.r / max(base.b, 0.001)) * smoothstep(0.3, 0.2, base.r);
	float large = textureLod(noise, place / 210.0, 2.0).r, middle = textureLod(noise, place / 47.0 + 0.3, 1.0).g, small = textureLod(noise, place / 13.0 + 0.7, 1.0).r;
	float lush = smoothstep(0.25, 0.75, 0.45 * large + 0.35 * middle + 0.2 * small);
	vec3 meadow = mix(vec3(0.085, 0.1, 0.031), vec3(0.04, 0.074, 0.017), lush) * (0.8 + 0.4 * small);
	w.grows = max(green, 0.85 * bank);
	w.colour = mix(base, mix(meadow, meadow * base / vec3(0.047, 0.107, 0.022), 0.45 * green), w.grows);
	w.colour = mix(w.colour, vec3(0.05, 0.04, 0.02) * (0.7 + 0.6 * small), 0.75 * w.wood);
	w.high = 0.6 + 0.9 * smoothstep(0.3, 0.8, middle * 0.6 + small * 0.4);
	w.rows = vec2(0.0);
	if (w.field > 0.0) {
		// Every field has a crop of its own. The fields are long strips that do not end side by side. The shares are estimates for summer.
		vec2 turned = vec2(0.94 * place.x + 0.34 * place.y, 0.94 * place.y - 0.34 * place.x);
		const vec2 SIZE = vec2(135.0, 340.0);
		float strip = floor(turned.x / SIZE.x);
		float end = turned.y / SIZE.y + chance_of(vec2(strip, 3.0));
		float crop = chance_of(vec2(strip, floor(end)));
		vec2 inside = vec2(fract(turned.x / SIZE.x), fract(end)) * SIZE;
		vec2 to_edge = min(inside, SIZE - inside);
		vec3 colour = vec3(0.235, 0.165, 0.062); // ripe grain
		float high = 1.0;
		if (crop < 0.2) { colour = vec3(0.046, 0.082, 0.015); high = 1.35; }       // maize
		else if (crop < 0.36) { colour = vec3(0.17, 0.13, 0.064); high = 0.3; }    // stubble
		else if (crop < 0.54) { colour = vec3(0.04, 0.078, 0.018); high = 0.55; }  // beet and potatoes
		else if (crop < 0.66) { colour = vec3(0.092, 0.064, 0.04); high = 0.0; }   // ploughed
		else if (crop < 0.8) { colour = vec3(0.062, 0.104, 0.024); high = 0.7; }   // clover and grass
		colour *= 0.82 + 0.36 * mix(middle, small, 0.4);
		// A strip of grass lies between two of them.
		float margin = smoothstep(2.2, 1.2, min(to_edge.x, to_edge.y) + small);
		w.colour = mix(w.colour, mix(colour, meadow, margin), w.field);
		w.high = mix(w.high, mix(high, 0.7, margin), w.field);
		w.grows = mix(w.grows, high > 0.0 ? 0.9 : margin, w.field);
		w.rows = turned;
	}
	return w;
}
#endif

// ---- For the newer effects. Materials.cs puts a #define in front of a shader for each of them that is switched on.

#ifdef TRANSLUCENT
// The bright spot of a light, after Blinn and Phong.
float shine(vec3 normal, vec3 view, vec3 light, float roughness) {
	float a = max(roughness * roughness, 0.02), power = 2.0 / (a * a) - 2.0;
	return pow(clamp(dot(normal, normalize(view + light)), 0.0, 1.0), max(power, 0.1)) * (power + 2.0) * 0.125 * clamp(dot(normal, light), 0.0, 1.0) * 0.08;
}
#endif

#ifdef MIRRORED
// The height of the water that is mirrored now, for the camera below it. See WaterMirror.cs.
global uniform float mirror_height;
const uint MIRROR_LAYER = 1u << 24u;

bool under_mirror(float height, uint layers) {
	return (layers & MIRROR_LAYER) != 0u && height < mirror_height;
}
#endif

// ---- Weathering

void cover(inout Surface s, vec3 colour, float roughness, float amount) {
	s.colour = mix(s.colour, colour, amount);
	s.roughness = mix(s.roughness, roughness, amount);
	s.metallic *= 1.0 - amount;
	s.slope *= 1.0 - 0.6 * amount;
}

// Colours in meshes are sRGB, like those of the textures.
vec3 linear(vec3 c) {
	return mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, lessThan(c, vec3(0.04045)));
}
