// How a block's face is lit, for the terrain's shader and the water's: by the sky as far as its
// light reaches the face, its light's red; by fire — torches and lanterns — warm whatever the time
// of day, as far as its light reaches, its green; and by crystals cold, its blue. The alpha is how
// much the blocks round a corner hide it, from 0.42 up, or below a third for a face that glows of
// itself, drawn as bright as its own light. And by what the hand holds, a lamp carried at the eye: as
// a lamp put there would, a level less a block away, but through whatever is between, to the faces
// turned toward it. Where the eye is the view says, so moving it changes no material. The terrain
// and the water import it by its path in the shaders folder, package::lighting.
import bevy_pbr::render::{
    forward_io::VertexOutput,
    mesh_bindings::mesh,
    mesh_view_bindings::view,
    pbr_functions,
    pbr_types,
};

// What lights a material's faces besides the sky: how rough and how shiny they are, how much
// daylight there is now, the color of fire's light and of the crystals', and how bright the light
// the hand holds is, fire's and the crystals', from 0 to 1.
struct Lighting {
    roughness: f32,
    reflectance: f32,
    daylight: f32,
    fire: vec3<f32>,
    crystal: vec3<f32>,
    held: vec2<f32>,
}

// How bright a light level from 0 to 1 looks, as the genre's curve has it: a block from the lamp
// nearly as bright as the lamp, and half way out far less than half.
fn brightness(level: f32) -> f32 {
    return level / (4.0 - 3.0 * level);
}

// A face's color where a pixel is, `color` its texture's and `light` how lit it is, as above:
// lit, shadowed and fogged as Bevy's own surfaces are, the mesh's flags saying it receives shadows.
fn lit(in: VertexOutput, is_front: bool, color: vec4<f32>, light: vec4<f32>, lighting: Lighting) -> vec4<f32> {
    let glows = light.a < 0.33;
    let occlusion = select(light.a, 1.0, glows);

    var surface = pbr_types::pbr_input_new();
    @if(VERTEX_OUTPUT_INSTANCE_INDEX)
    surface.flags = mesh[in.instance_index].flags;
    surface.material.flags |= pbr_types::STANDARD_MATERIAL_FLAGS_FOG_ENABLED_BIT;
    surface.material.base_color = vec4(select(color.rgb * light.r * occlusion, vec3(0.0), glows), color.a);
    surface.material.perceptual_roughness = lighting.roughness;
    surface.material.reflectance = vec3(lighting.reflectance);

    surface.frag_coord = in.position;
    surface.world_position = in.world_position;
    surface.world_normal = pbr_functions::prepare_world_normal(in.world_normal, true, is_front);
    surface.N = normalize(surface.world_normal);

    // The light the hand holds, a level less a block away, on the faces turned toward it.
    let toward = view.world_position - in.world_position.xyz;
    let facing = select(0.0, 1.0, dot(surface.N, toward) > 0.0);
    let held = max(lighting.held - vec2(length(toward) / 15.0), vec2(0.0)) * facing;

    // A lamp's light, less what daylight already gives where the sky reaches: nothing beside a torch
    // in the open at noon, and all there is in a cave or at night.
    let unlit = clamp(1.0 - lighting.daylight * light.r, 0.0, 1.0) * occlusion;
    let lamps = lighting.fire * brightness(max(light.g, held.x)) + lighting.crystal * brightness(max(light.b, held.y));
    surface.material.emissive = vec4(color.rgb * max(lamps * unlit, vec3(select(0.0, 1.0, glows))), 0.0);

    surface.is_orthographic = view.clip_from_view[3].w == 1.0;
    surface.V = pbr_functions::calculate_view(in.world_position, surface.is_orthographic);

    let shaded = pbr_functions::apply_pbr_lighting(surface);
    return pbr_functions::main_pass_post_lighting_processing(surface, shaded);
}
