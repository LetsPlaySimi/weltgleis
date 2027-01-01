// The materials of a vehicle, as the engine makes them from a glTF file, and dirt on top. WearView.cs puts the first lines before it:
// how the faces are drawn, and a #define for each thing that a material has.

uniform vec4 base_colour : source_color = vec4(1.0);
uniform sampler2D texture_albedo : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
uniform vec3 uv_scale = vec3(1.0);
uniform vec3 uv_offset = vec3(0.0);
uniform float base_specular = 0.5;
uniform float base_roughness = 1.0;
uniform float base_metallic = 0.0;
uniform sampler2D texture_roughness : hint_default_white, repeat_enable, filter_linear_mipmap_anisotropic;
uniform vec4 roughness_channel = vec4(0.0, 1.0, 0.0, 0.0);
uniform sampler2D texture_metallic : hint_default_white, repeat_enable, filter_linear_mipmap_anisotropic;
uniform vec4 metallic_channel = vec4(0.0, 0.0, 1.0, 0.0);
#ifdef HAS_NORMAL
uniform sampler2D texture_normal : hint_normal, repeat_enable, filter_linear_mipmap_anisotropic;
uniform float normal_scale = 1.0;
#endif
#ifdef HAS_SHADE
uniform sampler2D texture_shade : hint_default_white, repeat_enable, filter_linear_mipmap_anisotropic;
uniform vec4 shade_channel = vec4(1.0, 0.0, 0.0, 0.0);
uniform float shade_light = 0.0;
#endif
#ifdef HAS_EMISSION
uniform vec4 emission : source_color = vec4(0.0);
uniform sampler2D texture_emission : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
uniform float emission_energy = 1.0;
uniform bool emission_multiplies = false;
uniform bool emission_has_picture = false;
#endif
#ifdef HAS_SCISSOR
uniform float scissor = 0.5;
#endif

#include "res://shaders/wear.gdshaderinc"

void vertex() {
	wear_place = wear_on_vehicle(vec4(VERTEX, 1.0));
	wear_normal = wear_on_vehicle(vec4(NORMAL, 0.0));
	UV = UV * uv_scale.xy + uv_offset.xy;
#ifdef HAS_SRGB_CORNERS
	COLOR.rgb = mix(pow((COLOR.rgb + 0.055) / 1.055, vec3(2.4)), COLOR.rgb / 12.92, lessThan(COLOR.rgb, vec3(0.04045)));
#endif
}

void fragment() {
	vec4 colour = base_colour * texture(texture_albedo, UV);
#ifdef HAS_CORNERS
	colour *= COLOR;
#endif
	float rough = dot(texture(texture_roughness, UV), roughness_channel) * base_roughness;
	float metal = dot(texture(texture_metallic, UV), metallic_channel) * base_metallic;
#ifdef HAS_NORMAL
	NORMAL_MAP = texture(texture_normal, UV).rgb;
	NORMAL_MAP_DEPTH = normal_scale;
#endif
#ifdef HAS_SHADE
#ifdef SHADE_ON_UV2
	AO = dot(texture(texture_shade, UV2), shade_channel);
#else
	AO = dot(texture(texture_shade, UV), shade_channel);
#endif
	AO_LIGHT_AFFECT = shade_light;
#endif
#ifdef HAS_EMISSION
	vec3 glow = emission_has_picture ? texture(texture_emission, UV).rgb : vec3(emission_multiplies ? 1.0 : 0.0);
	EMISSION = (emission_multiplies ? emission.rgb * glow : emission.rgb + glow) * emission_energy;
#endif
#ifdef SHINY
	// Two layers of clear varnish over the colour. Dirt lies on top of it and takes the shine away. An estimate.
	rough *= 0.3;
	// Light goes through the colour more than once before it leaves the varnish, which makes the colour deeper.
	colour.rgb = 0.85 * pow(colour.rgb, vec3(1.3));
#endif
	float alpha = colour.a;
#ifdef SEEN_THROUGH
	// The model shows this pane only from the front. From behind there is just the dirt on it.
	if (!FRONT_FACING) alpha = 0.0;
#endif
	wear(colour.rgb, rough, metal, alpha);
#ifdef UNEVEN
	vec3 metal_slope = uneven_metal();
	NORMAL = normalize(NORMAL - mat3(VIEW_MATRIX) * mat3(MODEL_MATRIX) * (wear_y.xyz * metal_slope.y + wear_z.xyz * metal_slope.z));
#endif
	ALBEDO = colour.rgb;
	ROUGHNESS = rough;
	METALLIC = metal;
	SPECULAR = base_specular;
#ifdef SHINY
	SPECULAR = mix(0.75, base_specular, smoothstep(0.15, 0.6, rough));
#endif
#ifdef HAS_ALPHA
	ALPHA = alpha;
#endif
#ifdef HAS_SCISSOR
	ALPHA = colour.a;
	ALPHA_SCISSOR_THRESHOLD = scissor;
#endif
}
