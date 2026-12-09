// Positions and velocities are float4 with w unused, for GPU alignment

float DistanceSq(float4 p1, float4 p2);
float Pow3(float x);

// Velocity change that slows two particles closing in on each other. Used for boundary friction
float4 ViscosityImpulse(float deltaTime, float strength, float relativeDistance, float inwardVelocity, float4 unitVector)
{
    return deltaTime * (1.0 - relativeDistance) * strength * inwardVelocity * unitVector;
}

// Smoothing kernel for density: largest at the centre, zero at the radius
float Poly6(float distanceSq, float radiusSq, float factor)
{
    return factor * Pow3(max(radiusSq - distanceSq, 0.0));
}

// Cohesion kernel (Akinci et al. 2013): pulls neighbours together, but pushes closer than about 0.28 of the radius so
// particles can't clump. factor = 32 / (π h⁹)
float CohesionKernel(float distance, float radius, float factor)
{
    float spline = Pow3((radius - distance) * distance);
    if (2.0 * distance <= radius)
        spline = 2.0 * spline - Pow3(radius * radius) / 64.0;
    return factor * spline;
}

// How much of a particle counts towards a square column: 1 at its centre, 0 at its edge
float ColumnWeight(float2 offset, float halfWidth)
{
    float2 weight = saturate(1.0 - abs(offset) / halfWidth);
    return weight.x * weight.y;
}

// Density a wall adds to a nearby particle, as if there were fluid beyond it
float3 WallDensity(float3 x)
{
    float3 x2 = x * x;
    float3 integral = x * (1.0 + x2 * (-4.0 / 3.0 + x2 * (6.0 / 5.0 + x2 * (-4.0 / 7.0 + x2 / 9.0))));
    return 0.5 - 315.0 / 256.0 * integral;
}

// How that wall density changes as the particle moves towards the wall
float3 WallDensityGradient(float3 x, float radius)
{
    float3 y = 1.0 - x * x;
    return 315.0 / (256.0 * radius) * y * y * y * y;
}

// A position in 8 bytes for the rewind history: each axis as 16 bits across the box, x and y in .x, z in .y.
// Matches FluidMath3D.PackPosition
uint2 PackPosition(float3 position, float3 halfSize)
{
    uint3 q = (uint3)round(saturate((position + halfSize) / (2.0 * halfSize)) * 65535.0);
    return uint2(q.x | (q.y << 16), q.z);
}

float3 UnpackPosition(uint2 packed, float3 halfSize)
{
    float3 q = float3(packed.x & 0xFFFF, packed.x >> 16, packed.y & 0xFFFF);
    return q / 65535.0 * (2.0 * halfSize) - halfSize;
}

float DistanceSq(float4 p1, float4 p2)
{
    float3 d = p2.xyz - p1.xyz;
    return dot(d, d);
}

float Pow3(float x)
{
    return x * x * x;
}
