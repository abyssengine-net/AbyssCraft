// The sun: a square of pixels, as the blocks are drawn, its corners cut so it reads round and its
// edge a deeper gold. Drawn its color whatever the lights are, `shine` times brighter than white so
// the camera's bloom spreads a glow round it, and never fogged, as the sky behind it is not: it is
// drawn past where the fog is whole.
import bevy_pbr::render::forward_io::VertexOutput;

struct Params {
    @color @default(1.0, 0.98, 0.84, 1.0) core: vec4<f32>,
    @color @default(1.0, 0.9, 0.5, 1.0) middle: vec4<f32>,
    @color @default(1.0, 0.76, 0.28, 1.0) rim: vec4<f32>,
    @default(8.0) pixels: f32,
    @default(1.0) shine: f32,
}

@group(constants::MATERIAL_BIND_GROUP) @binding(0) var<uniform> params: Params;

@fragment
fn fragment(in: VertexOutput) -> @location(0) vec4<f32> {
    var color = params.core;
    @if(VERTEX_UVS_A) {
        let last = params.pixels - 1.0;
        let cell = min(floor(in.uv * params.pixels), vec2(last));

        // How many pixels in from the nearest edge, across and up: a corner pixel is in from neither.
        let inward = min(cell, vec2(last) - cell);
        if (inward.x + inward.y < 1.0) {
            discard;
        }

        let depth = min(inward.x, inward.y);
        if (depth < 1.0) {
            color = params.rim;
        } else if (depth < 2.0) {
            color = params.middle;
        }
    }
    return vec4(color.rgb * params.shine, color.a);
}
