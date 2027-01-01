#[vertex]
#version 450
// The last step of the motion blur: puts the blurred landscape into the picture, before the engine draws glass, signs and smoke on top.
// It is drawn and not copied, because the picture may have several samples for each pixel. See MotionBlur.cs.

void main() {
	gl_Position = vec4(vec2(gl_VertexIndex == 1 ? 3.0 : -1.0, gl_VertexIndex == 2 ? 3.0 : -1.0), 0.0, 1.0);
}

#[fragment]
#version 450

layout(set = 0, binding = 0) uniform sampler2D blurred;
layout(location = 0) out vec4 colour;

void main() {
	colour = texelFetch(blurred, ivec2(gl_FragCoord.xy), 0);
	if (colour.a == 0.0) discard;
}
