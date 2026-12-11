// Apple Liquid Glass pixel shader (DirectX ps_3_0 for WPF ShaderEffect)
// Matches iyinchao/liquid-glass-studio optical model:
//   - Crystal-clear interior (minimal haze, true Snell's Law refraction)
//   - Padded backdrop sampling (c7) so rim refraction pulls from surrounding area
//   - Prismatic RGB chromatic dispersion across the curved bevel
//   - Exact pixel-scaled Fresnel grazing reflection (razor-thin 2-5px rim)
//   - Dual opposing directional specular glare arcs + crisp 1px specular edge

sampler2D implicitInputSampler : register(s0);
sampler2D backdropSampler      : register(s1);

float4 SizeAndRadius : register(c0); // (width, height, cornerRadius, shapeSmoothing)
float4 OpticalParams : register(c1); // (refThickness, refFactor, refDistance, refDispersion)
float4 FresnelParams : register(c2); // (fresnelRange, fresnelFactor, fresnelHardness, blurRadius)
float4 GlareParams   : register(c3); // (glareRange, glareFactor, glareHardness, glareAngleRad)
float4 GlareExtra    : register(c4); // (glareConvergence, glareOppositeFactor, darkEdgeWidth, darkEdgeFactor)
float4 TintColor     : register(c5); // (r, g, b, a)
float4 StyleFlags    : register(c6); // (hasBackdrop, isLightTheme, topSheen, rimThickness)
float4 BackdropMap   : register(c7); // (u0, v0, uScale, vScale) inside padded backdrop texture

float squircleSDF(float2 p, float2 halfSize, float r, float pExp)
{
    float2 inner = max(halfSize - r, float2(0.0, 0.0));
    float2 q = abs(p) - inner;
    float2 c = max(q, float2(0.0, 0.0));

    float cx = pow(max(c.x, 1e-5), pExp);
    float cy = pow(max(c.y, 1e-5), pExp);
    float outside = pow(max(cx + cy, 1e-10), 1.0 / pExp) - r;

    return min(max(q.x, q.y), 0.0) + outside;
}

float3 sampleBackdrop(float2 paddedUV, float isLight)
{
    float4 s = tex2D(backdropSampler, clamp(paddedUV, float2(0.002, 0.002), float2(0.998, 0.998)));
    float3 baseBg = (isLight > 0.5)
        ? float3(0.949, 0.949, 0.969)  // #F2F2F7
        : float3(0.039, 0.024, 0.031); // #0A0608
    return s.rgb + baseBg * (1.0 - s.a);
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 size = max(SizeAndRadius.xy, float2(2.0, 2.0));
    float2 halfSize = size * 0.5;
    float minHalf = min(halfSize.x, halfSize.y);
    float r = min(max(SizeAndRadius.z, 0.0), minHalf);

    // Pure circle/pill when radius == minHalf; smooth Apple squircle for cards/rects
    float rectness = saturate((minHalf - r) / max(minHalf * 0.25, 1.0));
    float pExp = 2.0 + 0.85 * saturate(SizeAndRadius.w) * rectness;

    float2 pxPos = (uv - 0.5) * size;
    float d = squircleSDF(pxPos, halfSize, r, pExp);

    float alpha = 1.0 - smoothstep(-0.75, 0.75, d);
    if (alpha <= 0.001)
        return float4(0.0, 0.0, 0.0, 0.0);

    // Outward SDF normal
    float dx = squircleSDF(pxPos + float2(1.0, 0.0), halfSize, r, pExp)
             - squircleSDF(pxPos - float2(1.0, 0.0), halfSize, r, pExp);
    float dy = squircleSDF(pxPos + float2(0.0, 1.0), halfSize, r, pExp)
             - squircleSDF(pxPos - float2(0.0, 1.0), halfSize, r, pExp);
    float2 normal = normalize(float2(dx, dy) + float2(1e-6, 0.0));

    float nmerged = max(-d, 0.0);
    float refT = max(OpticalParams.x, 1.0);
    float refFactor = max(OpticalParams.y, 1.001);
    float refDist = OpticalParams.z;
    float refDisp = OpticalParams.w;

    // Snell's Law bevel refraction (iyinchao/liquid-glass-studio)
    float x_R_ratio = saturate(1.0 - nmerged / refT);
    float thetaI = asin(clamp(x_R_ratio * x_R_ratio, -0.999, 0.999));
    float thetaT = asin(clamp(sin(thetaI) / refFactor, -0.999, 0.999));
    float edgeFactor = (nmerged < refT) ? -tan(thetaT - thetaI) : 0.0;

    // Convert pixel refraction offset into padded backdrop UV space
    float2 uvPerPx = BackdropMap.zw / size;
    float2 refractUV = -normal * (edgeFactor * refDist) * uvPerPx;
    float2 bgUV = BackdropMap.xy + uv * BackdropMap.zw;

    float hasBackdrop = StyleFlags.x;
    float isLight = StyleFlags.y;

    float3 glassColor;
    if (hasBackdrop > 0.5)
    {
        float2 baseUV = bgUV + refractUV;

        // Subtle, clean frosted blur (keeps refracted details glossy instead of muddy)
        float blurPx = max(FresnelParams.w, 0.0);
        float3 blurred;
        if (blurPx > 0.35)
        {
            float2 blurStep = blurPx * uvPerPx;
            float3 c0 = sampleBackdrop(baseUV, isLight);
            float3 c1 = sampleBackdrop(baseUV + float2( blurStep.x,  blurStep.y), isLight);
            float3 c2 = sampleBackdrop(baseUV + float2(-blurStep.x,  blurStep.y), isLight);
            float3 c3 = sampleBackdrop(baseUV + float2( blurStep.x, -blurStep.y), isLight);
            float3 c4 = sampleBackdrop(baseUV + float2(-blurStep.x, -blurStep.y), isLight);
            blurred = c0 * 0.36 + (c1 + c2 + c3 + c4) * 0.16;
        }
        else
        {
            blurred = sampleBackdrop(baseUV, isLight);
        }

        // Strong prismatic RGB chromatic dispersion on the curved bevel
        if (edgeFactor > 0.001 && refDisp > 0.001)
        {
            float2 dispShift = refractUV * (0.20 * refDisp);
            float rCh = sampleBackdrop(baseUV - dispShift, isLight).r;
            float bCh = sampleBackdrop(baseUV + dispShift, isLight).b;
            float dispBlend = saturate(edgeFactor * 2.5);
            blurred.r = lerp(blurred.r, rCh, dispBlend);
            blurred.b = lerp(blurred.b, bCh, dispBlend);
        }

        // Subtle caustic luminance concentration along the curved lens bevel
        blurred *= (1.0 + saturate(edgeFactor) * ((isLight > 0.5) ? 0.12 : 0.38));

        // Subtle vibrancy / contrast boost through clear liquid glass + minimal tint
        if (isLight > 0.5)
        {
            glassColor = lerp(blurred, TintColor.rgb, TintColor.a);
            glassColor = lerp(glassColor, float3(0.99, 0.992, 1.0), 0.24);
        }
        else
        {
            // Keep background rich & clear; never wash out into milky gray
            glassColor = lerp(blurred * 1.06, TintColor.rgb, TintColor.a);
        }
    }
    else
    {
        glassColor = TintColor.rgb;
        float dispRim = saturate(edgeFactor * 1.6) * saturate(refDisp * 0.16);
        float3 prism = float3(
            0.84 + 0.16 * normal.x,
            0.90 + 0.10 * normal.y,
            0.96 - 0.16 * normal.x
        );
        glassColor = lerp(glassColor, prism, dispRim * 0.40);
    }

    // Exact liquid-glass-studio pixel-scaled Fresnel (tight 2-5px outer rim, NOT wide fog)
    float fresnelSlope = pow(500.0 / max(FresnelParams.x, 2.0), 2.0) / 1500.0;
    float fresnelBase = max(1.0 + d * fresnelSlope + FresnelParams.z, 0.0001);
    float fresnelFactor = saturate(pow(fresnelBase, 5.0)) * FresnelParams.y;
    glassColor = lerp(glassColor, float3(1.0, 1.0, 1.0), fresnelFactor);

    // Dual opposing directional specular glare arcs (tight outer bevel, sharp angular convergence)
    float glareSlope = pow(500.0 / max(GlareParams.x, 2.0), 2.0) / 1500.0;
    float glareGeoBase = max(1.0 + d * glareSlope + GlareParams.z, 0.0001);
    float glareGeo = saturate(pow(glareGeoBase, 5.0));

    float2 lightDir = float2(cos(GlareParams.w), sin(GlareParams.w));
    float dirAlign = dot(normal, lightDir);
    float sideBoost = (dirAlign > 0.0) ? 1.0 : GlareExtra.y;
    float glareAng = saturate((dirAlign * dirAlign) * sideBoost * GlareParams.y);
    glareAng = pow(max(glareAng, 1e-5), 0.35 + GlareExtra.x * 2.2);
    float glareWeight = saturate(glareAng * glareGeo);

    // Razor-crisp 1.2px specular glass rim modulated by light direction
    float rimThick = max(StyleFlags.w, 0.5);
    float rimMask = 1.0 - smoothstep(0.0, rimThick, nmerged);
    float rimIntensity = rimMask * (0.18 + 0.82 * glareAng) * ((isLight > 0.5) ? 0.85 : 0.72);

    glassColor = lerp(glassColor, float3(1.0, 1.0, 1.0), saturate(glareWeight * 0.78 + rimIntensity));

    // Optional subtle top inner dome sheen (kept very low so glass stays crystal clear)
    float topSheen = saturate(1.0 - uv.y * 2.6) * StyleFlags.z;
    glassColor = lerp(glassColor, float3(1.0, 1.0, 1.0), topSheen);

    // Subtle dark contrast micro-edge on non-lit arcs
    float shadowSide = 1.0 - saturate(dirAlign * dirAlign);
    float darkEdgeMask = (1.0 - smoothstep(0.0, max(GlareExtra.z, 0.3), nmerged)) * step(0.01, GlareExtra.z);
    float darkEdgeOpacity = GlareExtra.w * shadowSide * darkEdgeMask * ((isLight > 0.5) ? 0.14 : 0.28);
    glassColor *= (1.0 - darkEdgeOpacity);

    float outAlpha = (hasBackdrop > 0.5)
        ? alpha
        : (alpha * saturate(TintColor.a + glareWeight * 0.45 + rimIntensity * 0.55 + fresnelFactor * 0.35));

    return float4(glassColor * outAlpha, outAlpha);
}
