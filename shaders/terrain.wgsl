// The terrain: every block's faces, out of the block atlas, lit three ways. The sun, the moon and
// the sky light a face as far as the sky's light reaches it, its vertex color's red; fire —
// torches and lanterns — lights it warm whatever the time of day, as far as its light reaches, its
// green; and crystals light it cold, its blue. The alpha is how much the blocks round a corner hide
// it, from 0.42 up, or below a third for a face that glows of itself, drawn as bright as its own
// light. Leaves' and glass's material is cut out, and its shadow with it, by the prepass fragment
// at the end.
#ifdef PREPASS_PIPELINE
#import bevy_pbr::prepass_io::{VertexOutput, FragmentOutput}
#else
#import bevy_pbr::{
    forward_io::{VertexOutput, FragmentOutput},
    mesh_bindings::mesh,
    mesh_view_bindings::view,
    pbr_functions,
    pbr_types,
}
#endif

struct Params {
    tint: vec4<f32>, // = 1, 1, 1, 1
    fire_color: vec4<f32>, // = 1, 0.7, 0.4, 1
    crystal_color: vec4<f32>, // = 0.45, 0.85, 1, 1
    roughness: f32, // = 1
    reflectance: f32, // = 0.15
    cutoff: f32, // = 0.5
    daylight: f32, // = 1
}

@group(#{MATERIAL_BIND_GROUP}) @binding(0) var<uniform> params: Params;
@group(#{MATERIAL_BIND_GROUP}) @binding(1) var blocks: texture_2d<f32>;
@group(#{MATERIAL_BIND_GROUP}) @binding(2) var blocks_sampler: sampler;

// Its color where a pixel is: the block's texture, tinted.
fn surface_color(in: VertexOutput) -> vec4<f32> {
    var color = params.tint;
#ifdef VERTEX_UVS_A
    color *= textureSample(blocks, blocks_sampler, in.uv);
#endif
    return color;
}

#ifndef PREPASS_PIPELINE
// How bright a light level from 0 to 1 looks, as the genre's curve has it: a block from the lamp
// nearly as bright as the lamp, and half way out far less than half.
fn brightness(level: f32) -> f32 {
    return level / (4.0 - 3.0 * level);
}

@fragment
fn fragment(in: VertexOutput, @builtin(front_facing) is_front: bool) -> FragmentOutput {
    let color = surface_color(in);
#ifdef MAY_DISCARD
    if color.a < params.cutoff {
        discard;
    }
#endif

#ifdef VERTEX_COLORS
    let light = in.color;
#else
    let light = vec4(1.0, 0.0, 0.0, 1.0);
#endif

    let glows = light.a < 0.33;
    let occlusion = select(light.a, 1.0, glows);

    // Shadowed and fogged as Bevy's own surfaces are: the mesh's flags say it receives shadows.
    var surface = pbr_types::pbr_input_new();
#ifdef VERTEX_OUTPUT_INSTANCE_INDEX
    surface.flags = mesh[in.instance_index].flags;
#endif
    surface.material.flags |= pbr_types::STANDARD_MATERIAL_FLAGS_FOG_ENABLED_BIT;
    surface.material.base_color = vec4(select(color.rgb * light.r * occlusion, vec3(0.0), glows), color.a);
    surface.material.perceptual_roughness = params.roughness;
    surface.material.reflectance = vec3(params.reflectance);

    // A lamp's light, less what daylight already gives where the sky reaches: nothing beside a torch
    // in the open at noon, and all there is in a cave or at night.
    let unlit = clamp(1.0 - params.daylight * light.r, 0.0, 1.0) * occlusion;
    let lamps = params.fire_color.rgb * brightness(light.g) + params.crystal_color.rgb * brightness(light.b);
    surface.material.emissive = vec4(color.rgb * max(lamps * unlit, vec3(select(0.0, 1.0, glows))), 0.0);

    surface.frag_coord = in.position;
    surface.world_position = in.world_position;
    surface.world_normal = pbr_functions::prepare_world_normal(in.world_normal, true, is_front);
    surface.N = normalize(surface.world_normal);
    surface.is_orthographic = view.clip_from_view[3].w == 1.0;
    surface.V = pbr_functions::calculate_view(in.world_position, surface.is_orthographic);

    var out: FragmentOutput;
    out.color = pbr_functions::apply_pbr_lighting(surface);
    out.color = pbr_functions::main_pass_post_lighting_processing(surface, out.color);
    return out;
}
#else
// Leaves' and glass's depth and shadow: what their texture leaves out left out here too.
#ifdef PREPASS_FRAGMENT
@fragment
fn fragment(in: VertexOutput) -> FragmentOutput {
    if surface_color(in).a < params.cutoff {
        discard;
    }

    var out: FragmentOutput;
#ifdef NORMAL_PREPASS
    out.normal = vec4(in.world_normal * 0.5 + vec3(0.5), 1.0);
#endif
#ifdef UNCLIPPED_DEPTH_ORTHO_EMULATION
    out.frag_depth = in.unclipped_depth;
#endif
    return out;
}
#else
@fragment
fn fragment(in: VertexOutput) {
    if surface_color(in).a < params.cutoff {
        discard;
    }
}
#endif
#endif
