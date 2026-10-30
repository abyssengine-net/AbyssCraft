// The clouds: their color, shaded by each face's vertex color (tops lightest, undersides darkest),
// faded into the sky's color by how far across from the eye they are rather than by the fog, so
// they are seen at every view distance and still go into the sky at the horizon. Drawn their color
// whatever the lights are.
#import bevy_pbr::forward_io::VertexOutput

struct Params {
    cloud: vec4<f32>, // = 1, 1, 1, 1
    sky: vec4<f32>, // = 0.31, 0.53, 0.96, 1
    eye: vec4<f32>, // = 0, 0, 112, 192
}

@group(#{MATERIAL_BIND_GROUP}) @binding(0) var<uniform> params: Params;

@fragment
fn fragment(in: VertexOutput) -> @location(0) vec4<f32> {
#ifdef VERTEX_COLORS
    let shade = in.color.r;
#else
    let shade = 1.0;
#endif
    // eye: where the eye is across (x, z), then how far across the fading starts and where it is whole.
    let across = length(in.world_position.xz - params.eye.xy);
    let faded = smoothstep(params.eye.z, params.eye.w, across);
    return vec4(mix(params.cloud.rgb * shade, params.sky.rgb, faded), 1.0);
}
