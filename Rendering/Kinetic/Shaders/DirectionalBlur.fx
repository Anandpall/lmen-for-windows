// Directional motion-blur shader for kinetic lyric whip transitions.

sampler2D implicitInputSampler : register(s0);

float BlurAmount : register(c0); // UV streak half-width (0.0 = completely sharp)
float Angle      : register(c1); // Direction angle in radians (0 = horizontal)

float4 main(float2 uv : TEXCOORD) : COLOR
{
    if (BlurAmount <= 0.0005)
    {
        return tex2D(implicitInputSampler, uv);
    }

    float2 dir = float2(cos(Angle), sin(Angle)) * BlurAmount;
    float4 sum = float4(0, 0, 0, 0);

    sum += tex2D(implicitInputSampler, uv - dir * 1.0) * 0.045;
    sum += tex2D(implicitInputSampler, uv - dir * 0.8) * 0.070;
    sum += tex2D(implicitInputSampler, uv - dir * 0.6) * 0.095;
    sum += tex2D(implicitInputSampler, uv - dir * 0.4) * 0.115;
    sum += tex2D(implicitInputSampler, uv - dir * 0.2) * 0.125;
    sum += tex2D(implicitInputSampler, uv)             * 0.100;
    sum += tex2D(implicitInputSampler, uv + dir * 0.2) * 0.125;
    sum += tex2D(implicitInputSampler, uv + dir * 0.4) * 0.115;
    sum += tex2D(implicitInputSampler, uv + dir * 0.6) * 0.095;
    sum += tex2D(implicitInputSampler, uv + dir * 0.8) * 0.070;
    sum += tex2D(implicitInputSampler, uv + dir * 1.0) * 0.045;

    return sum;
}
