// The clouds: their color, shaded by each face's vertex color (tops lightest, undersides darkest),
// faded into the sky behind them by how far across from the eye they are rather than by the fog, so
// they are seen at every view distance and still go into the sky at the horizon: the sky's color
// where they are seen, its horizon's blended into its top's by how high they are and its glow round
// the sun, as the camera's sky draws them. Drawn their color whatever the lights are.
import bevy_pbr::render::forward_io::VertexOutput;

struct Params {
    @color cloud: vec4<f32>,
    @color @default(0.31, 0.53, 0.96, 1.0) sky: vec4<f32>,
    @color @default(0.09, 0.21, 0.83, 1.0) top: vec4<f32>,
    @default(0.0, 0.0, 112.0, 192.0) eye: vec4<f32>,
    @default(64.0, 1.047, 0.0, 0.0) seen: vec4<f32>,
    @default(0.0, 1.0, 0.0, 24.0) toward: vec4<f32>,
    glow: vec4<f32>,
}

@group(constants::MATERIAL_BIND_GROUP) @binding(0) var<uniform> params: Params;

@fragment
fn fragment(in: VertexOutput) -> @location(0) vec4<f32> {
    var shade = 1.0;
    @if(VERTEX_COLORS)
    shade = in.color.r;
    // eye: where the eye is across (x, z), then how far across the fading starts and where it is
    // whole; seen: the eye's height, and how far above the horizon its color reaches, in radians;
    // toward: which way the light the sky glows round is, and how tight; glow: the glow straight at it.
    let across = length(in.world_position.xz - params.eye.xy);
    let faded = smoothstep(params.eye.z, params.eye.w, across);
    let way = normalize(in.world_position.xyz - vec3(params.eye.x, params.seen.x, params.eye.y));
    let high = asin(clamp(way.y, -1.0, 1.0));
    let sky = mix(params.sky.rgb, params.top.rgb, smoothstep(0.0, 1.0, clamp(high / params.seen.y, 0.0, 1.0)))
        + pow(max(dot(way, params.toward.xyz), 0.0), params.toward.w) * params.glow.rgb;
    return vec4(mix(params.cloud.rgb * shade, sky, faded), 1.0);
}
