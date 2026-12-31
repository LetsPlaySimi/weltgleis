// A tree far away: pictures of the near model from eight sides on one upright card. The card turns to the eye, and the light still
// comes from the right side, because the picture has normals.
shader_type spatial;
render_mode cull_disabled, skip_vertex_transform;
#include "weathering.gdshaderinc"

// Columns are the sides, twice, and rows the trees.
uniform sampler2D pictures : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D picture_normals : filter_linear_mipmap, repeat_disable;
uniform float rows = 1.0;
// Metres that each picture shows from the bottom to the top. The width is a fixed share of that.
uniform float heights[64];
instance uniform vec4 look = vec4(0.0);
const float SIDES = 8.0, WIDTH = 160.0 / 280.0;

varying float v_away;
varying flat float v_first;
varying flat float v_share;
varying vec2 v_place;
varying flat vec2 v_cell;
varying vec4 v_look;
varying flat mat3 v_turn;

void vertex() {
	vec3 root = MODEL_MATRIX[3].xyz;
	v_away = lod_distance(root);
	v_look = INSTANCE_CUSTOM + look;
	vec2 to_eye = normalize(lod_eye.xz - root.xz);
	// The angle at which the eye sees the model, in its own coordinates.
	vec3 local = normalize(inverse(mat3(MODEL_MATRIX)) * vec3(to_eye.x, 0.0, to_eye.y));
	float turn = fract(atan(local.x, local.z) / TAU) * SIDES;
	v_first = floor(turn);
	v_share = turn - v_first;
	int row = int(v_look.y * 64.0);
	v_cell = vec2(SIDES * floor(float(row) / rows), mod(float(row), rows));
	v_place = UV;
	// The card is one metre high until here. The picture begins half a metre below the ground.
	VERTEX = vec3(VERTEX.x * WIDTH * heights[row], VERTEX.y * heights[row] - 0.5, 0.0);
	float size = length(MODEL_MATRIX[0].xyz), height = length(MODEL_MATRIX[1].xyz);
	vec3 right = vec3(to_eye.y, 0.0, -to_eye.x);
	VERTEX = root + right * VERTEX.x * size + vec3(0.0, VERTEX.y * height, 0.0);
	vec3 forward = vec3(to_eye.x, 0.0, to_eye.y);
	v_turn = mat3(right, vec3(0.0, 1.0, 0.0), forward);
	if (lod_hidden(v_away)) VERTEX = root;
	VERTEX = (VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	NORMAL = vec3(0.0, 0.0, 1.0);
}

void fragment() {
	if (lod_dropped(v_away, FRAGCOORD.xy)) discard;
	// Between two sides both are seen, dot by dot.
	float dots = fract(52.9829189 * fract(dot(floor(FRAGCOORD.xy) + 17.0, vec2(0.06711056, 0.00583715))));
	float side = mod(v_first + step(dots, smoothstep(0.35, 0.65, v_share)), SIDES);
	vec2 cell = vec2(2.0 * SIDES, rows);
	vec2 uv = (vec2(side, 0.0) + v_cell + v_place) / cell;
	// The side jumps from pixel to pixel, so the size of the picture has to come from what does not.
	vec2 dx = dFdx(v_place) / cell, dy = dFdy(v_place) / cell;
	vec4 pixel = textureGrad(pictures, uv, dx, dy);
	vec2 size = vec2(textureSize(pictures, 0));
	float level = clamp(0.5 * log2(max(dot(dx * size, dx * size), dot(dy * size, dy * size))), 0.0, 5.0);
	// Small pictures lose the gaps and edges, so the limit has to follow.
	ALPHA = pixel.a * (1.0 + 0.2 * level) + 0.1;
	ALPHA_SCISSOR_THRESHOLD = 0.5;
	vec3 n = textureGrad(picture_normals, uv, dx, dy).rgb * 2.0 - 1.0;
	NORMAL = normalize((VIEW_MATRIX * vec4(v_turn * n, 0.0)).xyz);
	// The trunk keeps its colour.
	float leaf = smoothstep(0.02, 0.2, (pixel.g - pixel.b) / max(pixel.g, 0.01));
	vec3 warm = mix(vec3(1.0), mix(vec3(0.9, 1.0, 0.82), vec3(1.18, 1.05, 0.7), clamp(0.6 * v_look.w + 0.2, 0.0, 1.0)), leaf);
	// Twigs shade each other in the near models. Here that has to be part of the colour.
	ALBEDO = pixel.rgb * warm * (0.88 + 0.24 * v_look.x) * vec3(0.5, 0.56, 0.54);
	BACKLIGHT = pixel.rgb * vec3(0.95, 1.05, 0.5) * 0.16 * leaf;
	ROUGHNESS = 0.8;
	SPECULAR = 0.15;
}

#ifdef TRANSLUCENT
void light() {
	vec3 sun = ATTENUATION * LIGHT_COLOR / PI;
	float facing = dot(NORMAL, LIGHT);
	DIFFUSE_LIGHT += clamp(facing, 0.0, 1.0) * sun;
	DIFFUSE_LIGHT += (1.0 - clamp(facing, 0.0, 1.0)) * BACKLIGHT * sun;
	// See foliage.gdshader. A whole crown lets less through than a leaf.
	DIFFUSE_LIGHT += BACKLIGHT * 2.2 * pow(clamp(dot(-VIEW, LIGHT), 0.0, 1.0), 5.0) * sun;
}
#endif
