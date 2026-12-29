namespace Weltgleis.Game.Spikes;

static class Shaders
{
    /// <summary>Blends three ground textures by noise, slope and distance to the water.</summary>
    public const string Terrain = """
        shader_type spatial;
        uniform sampler2D grass_color : source_color, filter_linear_mipmap_anisotropic;
        uniform sampler2D grass_normal : hint_normal, filter_linear_mipmap_anisotropic;
        uniform sampler2D meadow_color : source_color, filter_linear_mipmap_anisotropic;
        uniform sampler2D rubble_color : source_color, filter_linear_mipmap_anisotropic;
        uniform sampler2D noise : filter_linear_mipmap;
        varying vec3 world;
        varying float slope;

        void vertex() {
            world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            slope = 1.0 - NORMAL.y;
        }

        void fragment() {
            vec2 uv = world.xz;
            float patches = texture(noise, uv / 90.0).r;
            float large = texture(noise, uv / 700.0 + 0.37).r;
            // Two scales hide the repetition of the texture.
            vec3 grass = mix(texture(grass_color, uv / 2.5).rgb, texture(grass_color, uv / 17.0).rgb, 0.4);
            vec3 meadow = mix(texture(meadow_color, uv / 3.5).rgb, texture(meadow_color, uv / 23.0).rgb, 0.4);
            vec3 rubble = texture(rubble_color, uv / 3.0).rgb;
            vec3 colour = mix(grass, meadow, smoothstep(0.45, 0.65, patches));
            float bare = max(smoothstep(0.22, 0.4, slope + (patches - 0.5) * 0.2),
                             1.0 - smoothstep(-6.2, -4.8, world.y));
            colour = mix(colour, rubble, bare);
            ALBEDO = colour * vec3(0.5, 0.56, 0.46) * mix(0.75, 1.2, large);
            NORMAL_MAP = texture(grass_normal, uv / 2.5).rgb;
            NORMAL_MAP_DEPTH = 0.6;
            ROUGHNESS = 0.95;
            SPECULAR = 0.15;
        }
        """;

    public const string Water = """
        shader_type spatial;
        uniform sampler2D waves : hint_normal, filter_linear_mipmap_anisotropic;
        varying vec2 world;

        void vertex() { world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz; }

        void fragment() {
            vec3 a = texture(waves, world / 14.0 + TIME * vec2(0.008, 0.03)).rgb;
            vec3 b = texture(waves, world / 37.0 + TIME * vec2(-0.004, 0.012)).rgb;
            NORMAL_MAP = mix(a, b, 0.5);
            NORMAL_MAP_DEPTH = 0.35;
            ALBEDO = vec3(0.035, 0.055, 0.045);
            ROUGHNESS = 0.06;
            SPECULAR = 0.5;
        }
        """;

    /// <summary>Alpha-cut tree image, lit as a soft volume rather than as a flat card.</summary>
    public const string Tree = """
        shader_type spatial;
        render_mode cull_disabled;
        uniform sampler2D image : source_color, filter_linear_mipmap_anisotropic;

        void fragment() {
            vec4 pixel = texture(image, UV);
            ALBEDO = pixel.rgb * COLOR.rgb * mix(1.0, 0.6, UV.y);
            ALPHA = pixel.a;
            ALPHA_SCISSOR_THRESHOLD = 0.4;
            ALPHA_ANTIALIASING_EDGE = 0.3;
            ALPHA_TEXTURE_COORDINATE = UV * vec2(textureSize(image, 0));
            NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
            BACKLIGHT = vec3(0.25, 0.3, 0.15);
            ROUGHNESS = 1.0;
            SPECULAR = 0.05;
        }
        """;

    public const string Grass = """
        shader_type spatial;
        render_mode cull_disabled;

        void fragment() {
            ALBEDO = mix(vec3(0.016, 0.03, 0.007), vec3(0.095, 0.125, 0.03), UV.y) * COLOR.rgb;
            NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
            BACKLIGHT = vec3(0.2, 0.25, 0.08);
            ROUGHNESS = 1.0;
            SPECULAR = 0.05;
        }
        """;
}
