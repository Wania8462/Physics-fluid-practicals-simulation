using Unity.Mathematics;

/// <summary>Fluid math for the C# side. FluidMath3D.hlsl has the GPU side</summary>
public static class FluidMath3D
{
    #region Smoothing kernels
    /// <summary>Scales Poly6 in FluidMath3D.hlsl so it integrates to 1 over its radius</summary>
    public static float Poly6Factor(float radius) => 315 / (64 * math.PI * math.pow(radius, 9));

    /// <summary>Scales the spiky kernel's gradient in the compute shader</summary>
    public static float SpikyGradientFactor(float radius) => 45 / (math.PI * math.pow(radius, 6));

    /// <summary>Scales CohesionKernel in FluidMath3D.hlsl (Akinci et al. 2013)</summary>
    public static float CohesionFactor(float radius) => 32 / (math.PI * math.pow(radius, 9));
    #endregion

    #region Particles
    /// <summary>Fluid one particle stands for: a cube of the spawn spacing</summary>
    public static float ParticleVolume(float spacing) => spacing * spacing * spacing;
    #endregion

    #region Fluid columns
    /// <summary>Height of fluid that a weight of one particle adds to a column</summary>
    /// <param name="columnArea">Floor area the particle's weight is spread over</param>
    public static float HeightPerParticle(float spacing, float columnArea) => ParticleVolume(spacing) / columnArea;
    #endregion

    #region Time
    /// <summary>
    /// How far to ease towards a target this step, so it takes the same time whatever the step length.
    /// After smoothingTime it's about two thirds of the way there. 0 jumps straight to it
    /// </summary>
    public static float SmoothingBlend(float deltaTime, float smoothingTime)
        => smoothingTime > 0 ? 1 - math.exp(-deltaTime / smoothingTime) : 1;

    /// <summary>Largest amplitude a sine wave at this frequency can have without its acceleration passing maxAcceleration</summary>
    public static float AmplitudeForAcceleration(float maxAcceleration, float frequency)
    {
        float omega = 2 * math.PI * frequency;
        return maxAcceleration / (omega * omega);
    }

    /// <summary>The phase after deltaTime at this frequency, wrapped to within ±2π</summary>
    public static float AdvancePhase(float phase, float frequency, float deltaTime)
        => (phase + 2 * math.PI * frequency * deltaTime) % (2 * math.PI);
    #endregion

    #region History
    /// <summary>Largest value one packed axis holds</summary>
    private const float PackedAxisMax = 65535;

    /// <summary>A position in 8 bytes: each axis as 16 bits across the box, x and y in the first uint, z in the second. Matches PackPosition in FluidMath3D.hlsl</summary>
    /// <param name="halfSize">Half the box the position is clamped into</param>
    public static uint2 PackPosition(float3 position, float3 halfSize)
    {
        uint3 q = (uint3)math.round(math.saturate((position + halfSize) / (2 * halfSize)) * PackedAxisMax);
        return new uint2(q.x | (q.y << 16), q.z);
    }

    /// <summary>Undoes PackPosition. Off by at most half of 2 * halfSize / 65535 on each axis</summary>
    public static float3 UnpackPosition(uint2 packed, float3 halfSize)
    {
        float3 q = new(packed.x & 0xFFFF, packed.x >> 16, packed.y & 0xFFFF);
        return q / PackedAxisMax * (2 * halfSize) - halfSize;
    }
    #endregion

    /// <summary>The vector, shortened to maxLength if it's longer</summary>
    public static float3 ClampLength(float3 vector, float maxLength)
        => math.normalizesafe(vector) * math.min(math.length(vector), maxLength);
}
