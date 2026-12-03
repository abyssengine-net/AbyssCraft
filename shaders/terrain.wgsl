// The terrain: every block's faces, out of the block atlas, lit by the sky, fire and crystals as
// their corners say (lighting.wgsl), times `light`; an item lying or flying, a mesh whose corners
// are all lit whole, is lit by its material's `light` alone, and a block's bits by their color.
// Leaves' and glass's material is cut out, and its shadow with it, by the prepass fragment at the end.
@if(PREPASS_PIPELINE)
import bevy_pbr::prepass::io::{VertexOutput, FragmentOutput};
@else
import bevy_pbr::render::forward_io::{VertexOutput, FragmentOutput};
@if(!PREPASS_PIPELINE)
import package::lighting::{Lighting, lit};

struct Params {
    @color tint: vec4<f32>,
    @color @default(1.0, 0.7, 0.4, 1.0) fire_color: vec4<f32>,
    @color @default(0.45, 0.85, 1.0, 1.0) crystal_color: vec4<f32>,
    @default(1.0) @range(0.0, 1.0) roughness: f32,
    @default(0.15) @range(0.0, 1.0) reflectance: f32,
    @default(0.5) @range(0.0, 1.0) cutoff: f32,
    @default(1.0) @range(0.0, 1.0) daylight: f32,
    @default(1.0, 1.0, 1.0, 1.0) light: vec4<f32>,
    held_light: vec4<f32>,
}

@group(constants::MATERIAL_BIND_GROUP) @binding(0) var<uniform> params: Params;
@group(constants::MATERIAL_BIND_GROUP) @binding(1) var blocks: texture_2d<f32>;
@group(constants::MATERIAL_BIND_GROUP) @binding(2) var blocks_sampler: sampler;

// Its color where a pixel is: the block's texture, tinted.
fn surface_color(in: VertexOutput) -> vec4<f32> {
    var color = params.tint;
    @if(VERTEX_UVS_A)
    color *= textureSample(blocks, blocks_sampler, in.uv);
    return color;
}

@if(!PREPASS_PIPELINE)
@fragment
fn fragment(in: VertexOutput) -> FragmentOutput {
    let color = surface_color(in);
    @if(MAY_DISCARD)
    if color.a < params.cutoff {
        discard;
    }

    var light = vec4(1.0, 0.0, 0.0, 1.0) * params.light;
    @if(VERTEX_COLORS)
    light = in.color * params.light;

    var out: FragmentOutput;
    let lighting = Lighting(
        params.roughness,
        params.reflectance,
        params.daylight,
        params.fire_color.rgb,
        params.crystal_color.rgb,
        params.held_light.xy,
    );
    // Whole wherever it is drawn, as Bevy's own surfaces are: the texture's alpha, a far leaf's
    // mipmap's 0.81, says where it is cut out and not how see-through what is left is. And lit as
    // it faces from whichever side it is seen, as the genre lights a face: a plant's planes have the
    // ground's normal, and turned round from behind they were lit as a face looking down, a flower
    // going dark the moment the eye crossed its plane.
    out.color = vec4(lit(in, true, color, light, lighting).rgb, 1.0);
    return out;
}

// Leaves' and glass's depth and shadow: what their texture leaves out left out here too.
@if(PREPASS_PIPELINE && PREPASS_FRAGMENT)
@fragment
fn fragment(in: VertexOutput) -> FragmentOutput {
    if surface_color(in).a < params.cutoff {
        discard;
    }

    var out: FragmentOutput;
    @if(NORMAL_PREPASS)
    out.normal = vec4(in.world_normal * 0.5 + vec3(0.5), 1.0);
    @if(UNCLIPPED_DEPTH_ORTHO_EMULATION)
    out.frag_depth = in.unclipped_depth;
    return out;
}

@if(PREPASS_PIPELINE && !PREPASS_FRAGMENT)
@fragment
fn fragment(in: VertexOutput) {
    if surface_color(in).a < params.cutoff {
        discard;
    }
}
