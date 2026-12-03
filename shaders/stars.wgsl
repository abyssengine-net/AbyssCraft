// The stars: a square of a pixel or two each, as bright as its vertex color says, added to the sky
// behind them as night falls, whatever its color there. Drawn their color whatever the lights are,
// and never fogged, as the sky behind them is not: they are drawn past where the fog is whole. Added,
// the material's alpha mode: what is returned is light, its alpha nothing.
import bevy_pbr::render::forward_io::VertexOutput;

struct Params {
    @default(1.0) shine: f32,
}

@group(constants::MATERIAL_BIND_GROUP) @binding(0) var<uniform> params: Params;

@fragment
fn fragment(in: VertexOutput) -> @location(0) vec4<f32> {
    var bright = 1.0;
    @if(VERTEX_COLORS)
    bright = in.color.r;
    return vec4(vec3(1.0, 1.0, 0.96) * bright * params.shine, 0.0);
}
