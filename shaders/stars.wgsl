// The stars: a square of a pixel or two each, as bright as its vertex color says, shining out of the
// sky's own color as night falls. Drawn their color whatever the lights are, and never fogged, as the
// sky behind them is not: they are drawn past where the fog is whole.
#import bevy_pbr::forward_io::VertexOutput

struct Params {
    sky: vec4<f32>, // = 0.02, 0.03, 0.07, 1
    shine: f32, // = 1
}

@group(#{MATERIAL_BIND_GROUP}) @binding(0) var<uniform> params: Params;

@fragment
fn fragment(in: VertexOutput) -> @location(0) vec4<f32> {
#ifdef VERTEX_COLORS
    let bright = in.color.r;
#else
    let bright = 1.0;
#endif
    return vec4(mix(params.sky.rgb, vec3(1.0, 1.0, 0.96), bright * params.shine), 1.0);
}
