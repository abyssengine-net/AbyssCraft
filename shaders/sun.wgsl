// The sun: a square of pixels, as the blocks are drawn, its corners cut so it reads round and its
// edge a deeper gold. Drawn its color whatever the lights are, and never fogged, as the sky behind
// it is not: it is drawn past where the fog is whole.
#import bevy_pbr::forward_io::VertexOutput

struct Params {
    core: vec4<f32>, // = 1, 0.98, 0.84, 1
    middle: vec4<f32>, // = 1, 0.9, 0.5, 1
    rim: vec4<f32>, // = 1, 0.76, 0.28, 1
    pixels: f32, // = 8
}

@group(#{MATERIAL_BIND_GROUP}) @binding(0) var<uniform> params: Params;

@fragment
fn fragment(in: VertexOutput) -> @location(0) vec4<f32> {
#ifdef VERTEX_UVS_A
    let last = params.pixels - 1.0;
    let cell = min(floor(in.uv * params.pixels), vec2(last));

    // How many pixels in from the nearest edge, across and up: a corner pixel is in from neither.
    let inward = min(cell, vec2(last) - cell);
    if (inward.x + inward.y < 1.0) {
        discard;
    }

    let depth = min(inward.x, inward.y);
    if (depth < 1.0) {
        return params.rim;
    }

    if (depth < 2.0) {
        return params.middle;
    }
#endif
    return params.core;
}
