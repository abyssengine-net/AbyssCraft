// Water: lit as the terrain is (lighting.wgsl), its surface rising and falling with two swells that
// cross, and its top leaning as they do, so the sun and the moon glint off the waves. Only the
// corners on the surface move — a water block's top with none on it, a little under its block's
// top (Mesher.WaterTop) — and each by where it is, so the faces round a pool still meet. Blended
// and drawn from both sides; its shadow, Bevy's, stays where the still water is.
import bevy_pbr::render::{
    forward_io::{Vertex, VertexOutput, FragmentOutput, decompress_vertex},
    mesh_functions,
    mesh_view_bindings::globals,
    view_transformations::position_world_to_clip,
};
import package::lighting::{Lighting, lit};

struct Params {
    @color tint: vec4<f32>,
    @color @default(1.0, 0.7, 0.4, 1.0) fire_color: vec4<f32>,
    @color @default(0.45, 0.85, 1.0, 1.0) crystal_color: vec4<f32>,
    @default(0.25) @range(0.0, 1.0) roughness: f32,
    @default(0.4) @range(0.0, 1.0) reflectance: f32,
    @default(1.0) @range(0.0, 1.0) daylight: f32,
    @default(0.05) wave_height: f32,
    @default(1.0) wave_speed: f32,
    held_light: vec4<f32>,
}

@group(constants::MATERIAL_BIND_GROUP) @binding(0) var<uniform> params: Params;
@group(constants::MATERIAL_BIND_GROUP) @binding(1) var blocks: texture_2d<f32>;
@group(constants::MATERIAL_BIND_GROUP) @binding(2) var blocks_sampler: sampler;

// How far up its block the surface is: Mesher.WaterTop.
const SURFACE: f32 = 0.875;

// How high the waves are at (x, z) now, and how steeply they slope along x and along z.
fn waves(at: vec2<f32>) -> vec3<f32> {
    let time = globals.time * params.wave_speed;
    let first = 0.9 * at.x + 1.7 * time;
    let second = 0.7 * at.y - 1.3 * time + 1.0;
    let height = params.wave_height;
    return vec3(
        height * (0.6 * sin(first) + 0.4 * sin(second)),
        height * 0.54 * cos(first),
        height * 0.28 * cos(second),
    );
}

@vertex
fn vertex(packed: Vertex) -> VertexOutput {
    // Its corners as Bevy's own mesh shader reads them, which it may have packed small.
    let vertex = decompress_vertex(packed, packed.instance_index);
    var out: VertexOutput;
    let world_from_local = mesh_functions::get_world_from_local(vertex.instance_index);
    var at = mesh_functions::mesh_position_local_to_world(world_from_local, vec4(vertex.position, 1.0));
    var normal = mesh_functions::mesh_normal_local_to_world(vertex.normal, vertex.instance_index);

    if abs(fract(at.y) - SURFACE) < 0.01 {
        let wave = waves(at.xz);
        at.y += wave.x;
        if abs(normal.y) > 0.5 {
            normal = normalize(vec3(-wave.y, 1.0, -wave.z)) * sign(normal.y);
        }
    }

    out.world_position = at;
    out.position = position_world_to_clip(at.xyz);
    out.world_normal = normal;
    @if(VERTEX_UVS_A)
    out.uv = vertex.uv;
    @if(VERTEX_COLORS)
    out.color = vertex.color;
    @if(VERTEX_OUTPUT_INSTANCE_INDEX)
    out.instance_index = vertex.instance_index;
    return out;
}

@fragment
fn fragment(in: VertexOutput, @builtin(front_facing) is_front: bool) -> FragmentOutput {
    var color = params.tint;
    @if(VERTEX_UVS_A)
    color *= textureSample(blocks, blocks_sampler, in.uv);

    var light = vec4(1.0, 0.0, 0.0, 1.0);
    @if(VERTEX_COLORS)
    light = in.color;

    var out: FragmentOutput;
    let lighting = Lighting(
        params.roughness,
        params.reflectance,
        params.daylight,
        params.fire_color.rgb,
        params.crystal_color.rgb,
        params.held_light.xy,
    );
    out.color = lit(in, is_front, color, light, lighting);
    return out;
}
