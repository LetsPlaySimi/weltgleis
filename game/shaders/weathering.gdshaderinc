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
const int BALLAST = 0, CONCRETE = 1, RUST = 2, RUST_DARK = 3, ASPHALT = 4, WOOD = 5, BARK_ROUGH = 6, BARK_SMOOTH = 7, GRASS = 8, ZINC = 9, PAINT = 10;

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

// A meadow is not one colour: lush places, dry ones, and where little grows. PLACE is in metres on the globe.
vec3 meadow_patches(vec2 place) {
	float large = textureLod(noise, place / 210.0, 2.0).r, middle = textureLod(noise, place / 47.0 + 0.3, 1.0).g, small = textureLod(noise, place / 13.0 + 0.7, 1.0).r;
	float lush = smoothstep(0.2, 0.8, 0.45 * large + 0.35 * middle + 0.2 * small);
	return mix(vec3(1.42, 1.14, 0.74), vec3(0.66, 0.88, 0.62), lush) * (0.82 + 0.36 * small);
}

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
