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

    /// <summary>The vector, shortened to maxLength if it's longer</summary>
    public static float3 ClampLength(float3 vector, float maxLength)
        => math.normalizesafe(vector) * math.min(math.length(vector), maxLength);
}
