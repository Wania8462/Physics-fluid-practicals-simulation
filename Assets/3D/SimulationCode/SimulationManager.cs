using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Serialization;

/// <summary>Simulation settings shown in the inspector</summary>
[Serializable]
public struct SimulationSettings3D
{
    [Header("General")]
    public float interactionRadius;
    public float gravity;
    public float collisionDamping;

    [Header("Density")]
    [Tooltip("PBF iterations per step. More keeps deep fluid less compressed")]
    public int solverIterations;
    // ponytail: the safe value depends on spacing and interactionRadius, retune it if they change
    [Tooltip("Softens the density constraint. Below about 0.02 (spacing 3, radius 6) the solver overshoots and the fluid blows apart, higher is springier")]
    public float relaxation;
    [Tooltip("Strength k of the s_corr term that keeps particles from clumping, 0.1 in the PBF paper")]
    public float artificialPressure;
    [Tooltip("Pulls neighbouring particles together, mostly at the free surface, so the fluid holds together instead of scattering. Sim acceleration, 0 turns it off")]
    public float cohesion;
    [Tooltip("Sim mass per sim unit³. Only sets the particles' mass, the fluid's packing doesn't change")]
    public float restDensity;

    [Header("Viscosity")]
    [Tooltip("XSPH viscosity: how fast each particle's velocity evens out with its neighbours', per sim second. 0 turns it off")]
    [FormerlySerializedAs("lowViscosity")]
    public float viscosity;

    [Header("Rigid bodies")]
    public float boundaryFriction;
    public float bodyFriction;
    public RigidBodySettings3D[] bodies;
}

/// <summary>Runs the fluid and rigid body simulation on the GPU</summary>
public partial class SimulationManager : MonoBehaviour
{
    [Header("Simulation")]
    [SerializeField] internal bool paused;
    [SerializeField] public float particleRadius = 0.5f;
    [SerializeField] internal SimulationSettings3D settings;

    [Header("Time")]
    [SerializeField] private int targetFrameRate = 120;
    [SerializeField] private bool useRealDeltaTime;
    [SerializeField] private float fakeFramerate = 120;

    [Header("Readings")]
    [Tooltip("Seconds the drawn body forces take to ease about two thirds of the way to a new value. 0 draws them raw")]
    [SerializeField] private float forceSmoothingTime = 0.25f;
    [Tooltip("How near fluid has to be to a body's surface to count as touching it, in particle spacings. Lower it if floating bodies read too submerged. Keep it under interactionRadius")]
    [SerializeField] private float wetDistance = 1.5f;

    [Header("Dragging objects")]
    [Tooltip("Top speed of a thrown object, in sim units per second. At 120 steps per second, above about 360 it moves more than a particle spacing per step and can pass through fluid")]
    [SerializeField] private float maxThrowSpeed = 300;
    [Tooltip("Seconds of dragging that decide a throw's velocity. Higher ignores flicks, lower follows the last movement. 0 uses only the last frame")]
    [SerializeField] private float throwSmoothingTime = 0.05f;
    [Tooltip("Degrees per second a dragged cube turns towards lying flat while it's pushed into a wall")]
    [SerializeField] private float wallAlignSpeed = 180;

    [Header("References")]
    [SerializeField] private ComputeShader compute;
    [SerializeField] private Spawn3DParticles spawn;
    private SPValues3D SP;

    /// <summary>Raised when the buffers are rebuilt, so the renderers can rebind them</summary>
    public event Action<SimulationManager> BuffersChanged;
    /// <summary>Raised every frame, even when paused, so the renderers draw</summary>
    public event Action StepFinished;
    /// <summary>Raised before each simulation step with its length in sim seconds, so bodies can be driven</summary>
    public event Action<float> StepStarting;

    [HideInInspector] public int numParticles;
    [HideInInspector] public int numBoundaryParticles;
    public float InteractionRadius => settings.interactionRadius;
    /// <summary>Spawn spacing, which PBF holds the fluid at</summary>
    public float Spacing => spawn.Spacing;
    /// <summary>The tank the fluid is simulated in</summary>
    public Tank Tank => spawn.GetTank(particleRadius);
    /// <summary>Height of the top of the fluid as spawned</summary>
    public float SurfaceHeight => spawn.SurfaceHeight;
    /// <summary>Sim seconds simulated so far, which stops while paused. While rewound, the time of the frame shown</summary>
    public float SimulationTime { get; private set; }
    /// <summary>Sim seconds one step advances</summary>
    private float StepTime => useRealDeltaTime ? Time.deltaTime : 1 / fakeFramerate;

    /// <summary>Kernel ids by name, found the first time each kernel is used</summary>
    private readonly Dictionary<string, int> kernelIDs = new();
    /// <summary>Every GPU buffer, by its name in Simulation.compute</summary>
    public Dictionary<string, ComputeBuffer> Buffers = new();

    private RigidBodyData3D bodies;
    private int numBodies;

    /// <summary>Old body buffers, released next frame once nothing is drawing with them</summary>
    private readonly List<ComputeBuffer> replacedBuffers = new();

    /// <summary>Which body slot each scale uses, -1 if it isn't placed</summary>
    private readonly int[] scaleSlots = Enumerable.Repeat(-1, RigidBodies3D.MaxScales).ToArray();
    private Vector4[] scaleForces;
    private bool scaleReadingWanted;

    /// <summary>The body being dragged, -1 if there's none</summary>
    private int heldBody = -1;
    /// <summary>Smoothed velocity of the dragged body, which it keeps when released</summary>
    private float3 heldVelocity;

    /// <summary>Ids of the bodies asked about since the last measurement</summary>
    private readonly HashSet<int> submergedWanted = new();
    /// <summary>World up in each body's frame</summary>
    private Vector4[] submergedUps;
    /// <summary>For every boundary particle, non-zero if it touches fluid</summary>
    private uint[] boundaryWet;

    private int3 threadGroups;
    private int3 gridThreadGroups;
    private int3 boundaryThreadGroups;
    private int numScanSteps;

    private void Start()
    {
        Setup();
    }

    /// <summary>Whether the user is typing in a text field, so keys aren't hotkeys</summary>
    private static bool Typing()
    {
        GameObject selected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
        return selected && selected.TryGetComponent(out TMP_InputField input) && input.isFocused;
    }

    private void Update()
    {
        bool hotkeys = !Typing();

        if (hotkeys && Input.GetKeyDown(KeyCode.R))
            Setup();

        // The first Setup threw, so there's nothing to simulate
        if (SP == null) return;

        if (replacedBuffers.Count > 0)
        {
            ComputeHelper.Release(replacedBuffers);
            replacedBuffers.Clear();
            BuffersChanged?.Invoke(this);
        }

        // Space resumes or pauses, which while rewound plays forward to the present or holds the frame
        if (hotkeys && Input.GetKeyDown(KeyCode.Space))
            SetPaused(!paused);

        // B rewinds and the arrows step through earlier frames. Right in the present still steps a paused simulation
        bool historyKeyUsed = hotkeys && HistoryKeys();

        if (history.Viewing)
            PlayHistory(Time.unscaledDeltaTime);
        else if (!paused || !historyKeyUsed && hotkeys && Input.GetKeyDown(KeyCode.RightArrow))
            SimulationStep();
        else if (hotkeys && Input.GetKeyDown(KeyCode.PageDown))
        {
            for (int i = 0; i < 10; i++)
                SimulationStep();
        }

        UpdateComputeSettings();

        if (scaleReadingWanted)
            Buffers["BodyScaleForces"].ReadAsync<Vector4>(data => scaleForces = data.ToArray());
        scaleReadingWanted = false;

        MeasureSubmergedBodies();

        StepFinished?.Invoke();
    }

    /// <summary>Measures the bodies the UI asked about and requests the results</summary>
    private void MeasureSubmergedBodies()
    {
        if (submergedWanted.Count == 0) return;

        foreach (int id in submergedWanted)
        {
            int body = bodies.inspectorIndices.IndexOf(id);
            if (body < 0) continue;

            compute.SetInt("submergedBody", body);
            Dispatch("MeasureSubmergedBody", new int3(1, 1, 1));
        }

        submergedWanted.Clear();
        Buffers["BodySubmergedUp"].ReadAsync<Vector4>(data => submergedUps = data.ToArray());
        Buffers["BoundaryWet"].ReadAsync<uint>(data => boundaryWet = data.ToArray());
    }

    /// <summary>Sums the fluid in each depth meter's column into the DepthColumnSums buffer</summary>
    /// <param name="centres">Each column's centre on the floor, as (x, z)</param>
    public void MeasureDepthColumns(Vector4[] centres, float halfWidth)
    {
        compute.SetVectorArray("depthColumns", centres);
        compute.SetFloat("depthColumnHalfWidth", halfWidth);
        Dispatch("MeasureDepthColumns", new int3(1, 1, 1));
    }

    /// <summary>One step: gravity, the PBF solver with the bodies, body contacts, then viscosity and cohesion</summary>
    private void SimulationStep()
    {
        float dt = StepTime;
        compute.SetFloat("dt", dt);
        SimulationTime += dt;

        StepStarting?.Invoke(dt);

        Dispatch("ExternalForces", threadGroups);
        Dispatch("AdvancePredictedPositions", threadGroups);

        if (numBodies > 0)
        {
            DispatchPerBody("BodyAdvancePredictedStates");
            Dispatch("PlaceBoundaryParticles", boundaryThreadGroups);
        }

        BuildGrid();
        if (numBodies > 0)
            BuildBoundaryGrid();

        for (int i = 0; i < settings.solverIterations; i++)
        {
            Dispatch("CalculateLambdas", threadGroups);

            if (numBodies > 0)
                Dispatch("ClearBoundaryForceBuffers", boundaryThreadGroups);

            Dispatch("CalculateDeltaPositions", threadGroups);
            Dispatch("ApplyDeltaPositions", threadGroups);
            Dispatch("ResolveBoundaries", threadGroups);

            if (numBodies > 0)
            {
                DispatchPerBody("SumCouplingForces");
                DispatchPerBody("ApplyCouplingForces");
                Dispatch("PlaceBoundaryParticles", boundaryThreadGroups);
            }
        }

        if (numBodies > 0)
        {
            DispatchPerBody("SumContacts");
            DispatchPerBody("ApplyContacts");
            DispatchPerBody("BodyCalculateVelocity");
            Dispatch("PlaceBoundaryParticles", boundaryThreadGroups);
            Dispatch("ResolveBodyCollisions", threadGroups);

            // Same smoothing speed whatever the frame rate
            compute.SetFloat("forceSmoothing", FluidMath3D.SmoothingBlend(dt, forceSmoothingTime));
            DispatchPerBody("SmoothBodyForces");
        }

        Dispatch("ResolveBoundaries", threadGroups);

        Dispatch("CalculateVelocity", threadGroups);
        Dispatch("ViscosityAndCohesion", threadGroups);
        Dispatch("ApplySmoothedVelocities", threadGroups);

        RecordHistory();
    }

    /// <summary>Reorders the particles by grid cell, so neighbours are close in memory</summary>
    private void BuildGrid()
    {
        Dispatch("ClearGrid", gridThreadGroups);
        Dispatch("CountParticles", threadGroups);

        for (int i = 0; i < numScanSteps; i++)
        {
            compute.SetInt("scanStride", 1 << i);
            compute.SetInt("scanFlip", i % 2);
            Dispatch("ScanStep", gridThreadGroups);
        }

        Dispatch("ResetCursor", gridThreadGroups);
        Dispatch("Scatter", threadGroups);
        Dispatch("CopySortedParticles", threadGroups);
    }

    /// <summary>Sorts the boundary particles into grid cells</summary>
    private void BuildBoundaryGrid()
    {
        Dispatch("ClearBoundaryGrid", gridThreadGroups);
        Dispatch("CountBoundaryParticles", boundaryThreadGroups);

        for (int i = 0; i < numScanSteps; i++)
        {
            compute.SetInt("scanStride", 1 << i);
            compute.SetInt("scanFlip", i % 2);
            Dispatch("BoundaryScanStep", gridThreadGroups);
        }

        Dispatch("ResetBoundaryCursor", gridThreadGroups);
        Dispatch("ScatterBoundary", boundaryThreadGroups);
    }

    /// <summary>Runs a body kernel with one thread group per body</summary>
    private void DispatchPerBody(string kernel) => Dispatch(kernel, new int3(numBodies, 1, 1));

    private CommandBuffer markerBuffer;

    /// <summary>Runs a kernel. In the editor and development builds it's labelled for GPU profilers like Nsight or PIX</summary>
    private void Dispatch(string kernel, int3 groups)
    {
        if (!Debug.isDebugBuild)
        {
            compute.Dispatch(Kernel(kernel), groups);
            return;
        }

        // Profilers label it with the buffer's name. Runs straight away, so it sees the same shader settings as a plain
        // dispatch would
        markerBuffer ??= new CommandBuffer();
        markerBuffer.Clear();
        markerBuffer.name = kernel;
        markerBuffer.DispatchCompute(compute, Kernel(kernel), groups.x, groups.y, groups.z);
        Graphics.ExecuteCommandBuffer(markerBuffer);
    }

    private void OnValidate()
    {
        if (Buffers.ContainsKey("Positions"))
        {
            if (Buffers["Positions"] != null)
            {
                Application.targetFrameRate = targetFrameRate;
                UpdateComputeSettings();
            }
        }
    }

    /// <summary>Builds the particles, bodies and buffers from scratch. Also runs when R is pressed</summary>
    internal void Setup()
    {
        // First, so bad settings throw before anything is replaced
        Tank tank = Tank;
        SP = new(-tank.halfSize, tank.halfSize, settings.interactionRadius);

        // The rewound frames are of the old particles. The present is thrown away too, so there's nothing to go back to
        ForgetHistory();

        // Old buffers are released next frame, since draws already queued this frame may still use them
        replacedBuffers.AddRange(Buffers.Values);

        Buffers = new();

        QualitySettings.maxQueuedFrames = 2;
        Application.targetFrameRate = targetFrameRate;

        bodies = RigidBodies3D.Build(settings.bodies, spawn, settings.interactionRadius, tank);
        numBodies = bodies.NumBodies;
        numBoundaryParticles = bodies.NumBoundaryParticles;

        // Removes fluid spawned inside or too close to a body, then caps the count so it's exact
        float4[] positions = spawn.ApplyMaxParticles(
            RigidBodies3D.RemoveParticlesInsideBodies(spawn.InitializePositions(), bodies.settings, settings.interactionRadius * 0.5f));
        numParticles = positions.Length;
        Debug.Log($"Simulation manager: {numParticles} particles");

        CreateBuffers(positions);

        SetBuffers();
        SetComputeSettings();

        threadGroups = compute.GetThreadGroups(0, numParticles);
        gridThreadGroups = compute.GetThreadGroups(Kernel("ClearGrid"), SP.NumCells + 1);
        boundaryThreadGroups = compute.GetThreadGroups(0, numBoundaryParticles);

        // Number of passes needed to build the grid, rounded up to even
        numScanSteps = 0;
        while ((1 << numScanSteps) < SP.NumCells + 1) numScanSteps++;
        if (numScanSteps % 2 == 1) numScanSteps++;

        // The first step needs a grid before it builds its own
        BuildGrid();

        if (numBodies > 0)
        {
            BuildBoundaryGrid();
            Dispatch("CalculateBoundaryVolumes", boundaryThreadGroups);
        }

        BuffersChanged?.Invoke(this);
    }

    /// <summary>Whether another body can be added without going over RigidBodies3D.MaxBodies</summary>
    internal bool HasFreeBodySlot => settings.bodies.Count(slot => !slot.IsEmpty) < RigidBodies3D.MaxBodies;

    /// <summary>Adds a body to the first free slot and returns the slot as its id</summary>
    /// <returns>The body's id</returns>
    internal int AddBody(RigidBodySettings3D body)
    {
        if (!HasFreeBodySlot)
            throw new InvalidOperationException($"At most {RigidBodies3D.MaxBodies} rigid bodies are supported.");

        int id = Array.FindIndex(settings.bodies, slot => slot.IsEmpty);
        if (id < 0)
        {
            id = settings.bodies.Length;
            Array.Resize(ref settings.bodies, id + 1);
        }

        settings.bodies[id] = body;

        if (bodies == null) return id;

        BodiesChanging();
        ReadBodyStates();
        RigidBodies3D.AddBody(bodies, body, id, spawn);
        RebuildBodies();
        return id;
    }

    /// <summary>Removes a body. The other bodies keep moving</summary>
    internal void RemoveBody(int id)
    {
        CheckBodyId(id);
        if (IsScale(id))
            scaleSlots[Array.IndexOf(scaleSlots, id)] = -1;
            
        settings.bodies[id] = default;

        if (bodies == null) return;

        BodiesChanging();
        ReadBodyStates();
        RigidBodies3D.RemoveBody(bodies, id);
        RebuildBodies();
    }

    /// <summary>Changes a body's mass, in sim units</summary>
    internal void SetBodyMass(int id, float mass)
    {
        CheckBodyId(id);
        settings.bodies[id].boundaryBodyMass = mass;
    }

    /// <summary>Rebuilds a body with a new shape and size where it is now</summary>
    internal void ReshapeBody(int id, BodyShape3D shape, float radius)
    {
        CheckBodyId(id);
        ref RigidBodySettings3D body = ref settings.bodies[id];
        body.shape = shape;
        body.bodyRadius = radius;

        if (bodies == null) return;

        BodiesChanging();
        ReadBodyStates();
        RigidBodyState3D state = bodies.states[bodies.inspectorIndices.IndexOf(id)];

        body.bodyPosition = state.position.xyz;
        body.bodyRotation = ((Quaternion)new quaternion(state.rotation)).eulerAngles;

        RigidBodies3D.RemoveBody(bodies, id);
        RigidBodies3D.AddBody(bodies, body, id, spawn);
        RebuildBodies();
    }

    /// <summary>Places a scale. Only MoveBody moves it after that</summary>
    internal void AddScale(RigidBodySettings3D scale)
    {
        if (scaleSlots[scale.scale] >= 0)
            throw new InvalidOperationException($"Scale {scale.scale} is already there.");

        scaleSlots[scale.scale] = AddBody(scale);
    }

    /// <summary>Teleports a body to a new position and holds it still until ReleaseBody</summary>
    internal void MoveBody(int id, float3 position)
    {
        CheckBodyId(id);

        // Earlier frames can only be watched
        if (history.Viewing) return;

        // The first move of a drag and moves while paused don't count towards a throw
        float3 frameVelocity = heldBody == id && !paused ? (position - settings.bodies[id].bodyPosition) / StepTime : float3.zero;
        heldVelocity = math.lerp(heldVelocity, frameVelocity, FluidMath3D.SmoothingBlend(Time.deltaTime, throwSmoothingTime));
        heldBody = id;

        settings.bodies[id].bodyPosition = position;
        SetBodyState(id, position, float3.zero);
    }

    /// <summary>Turns a dragged cube towards lying flat on any wall it's pushed into</summary>
    /// <returns>The position, kept inside the walls</returns>
    internal float3 PressAgainstWalls(int id, float3 position)
    {
        CheckBodyId(id);
        float radius = settings.bodies[id].bodyRadius;
        float3 halfExtents = settings.bodies[id].CubeHalfExtents;

        // Wall contacts keep a body's surface this far from the centre
        float3 walls = Tank.innerHalfSize - Spacing;

        if (settings.bodies[id].shape != BodyShape3D.Cube || bodies == null)
            return math.clamp(position, radius - walls, walls - radius);

        int index = bodies.inspectorIndices.IndexOf(id);
        RigidBodyState3D state = bodies.states[index];
        Quaternion rotation = (Quaternion)new quaternion(state.rotation);

        for (int axis = 0; axis < 3; axis++)
        {
            float3x3 basis = new float3x3((quaternion)rotation);
            if (math.abs(position[axis]) <= walls[axis] - RigidBodyMath3D.BoxReach(basis, halfExtents)[axis]) continue;

            int nearest = RigidBodyMath3D.MostAlignedAxis(basis, axis);

            Vector3 wall = Vector3.zero;
            wall[axis] = math.sign(position[axis]);
            Vector3 face = basis[nearest] * math.sign(basis[nearest][axis] * wall[axis]);
            rotation = Quaternion.RotateTowards(rotation, Quaternion.FromToRotation(face, wall) * rotation, wallAlignSpeed * Time.deltaTime);
        }

        state.rotation = ((quaternion)rotation).value;
        bodies.states[index] = state;

        float3 reach = RigidBodyMath3D.BoxReach(new float3x3((quaternion)rotation), halfExtents);
        return math.clamp(position, reach - walls, walls - reach);
    }

    /// <summary>Lets go of a dragged body, which keeps the velocity it was dragged at. Scales stay still</summary>
    internal void ReleaseBody(int id)
    {
        float3 velocity = heldVelocity;
        heldBody = -1;
        heldVelocity = float3.zero;

        // The present is put back as it was, so it stays where it was let go
        if (history.Viewing) return;

        // Its window may have closed mid-drag
        if (!HasBody(id) || bodies == null || bodies.properties[bodies.inspectorIndices.IndexOf(id)].invMass == 0) return;

        SetBodyState(id, settings.bodies[id].bodyPosition, FluidMath3D.ClampLength(velocity, maxThrowSpeed));
    }

    /// <summary>Writes a body's position and velocity to the GPU. It stops spinning, its rotation stays as last read back</summary>
    internal void SetBodyState(int id, float3 position, float3 velocity)
    {
        if (bodies == null) return;

        int index = bodies.inspectorIndices.IndexOf(id);
        float4 at = new(position, 0);
        float4 rotation = bodies.states[index].rotation;
        RigidBodyState3D state = new() { position = at, rotation = rotation, prevPosition = at, prevRotation = rotation, velocity = new float4(velocity, 0) };
        Buffers["BodyStates"].SetElement(index, state);
    }

    /// <summary>Where a body is now. Stalls for a GPU readback</summary>
    internal Vector3 BodyPosition(int id)
    {
        CheckBodyId(id);
        ReadBodyStates();
        return bodies.states[bodies.inspectorIndices.IndexOf(id)].position.xyz;
    }

    /// <summary>Where a scale is, if it's placed</summary>
    public bool TryGetScalePosition(int scale, out Vector3 position)
    {
        int slot = scale >= 0 && scale < scaleSlots.Length ? scaleSlots[scale] : -1;
        position = slot >= 0 ? settings.bodies[slot].bodyPosition : default;
        return slot >= 0;
    }

    /// <summary>How hard the bodies push down on a scale. Lags a frame or two behind</summary>
    internal float ScaleForce(int scale)
    {
        ScaleSlot(scale);
        scaleReadingWanted = true;
        if (scaleForces == null) return 0;

        float force = 0;
        for (int i = scale; i < scaleForces.Length; i += RigidBodies3D.MaxScales)
            force += scaleForces[i].y;
        return force;
    }

    /// <summary>Only bodies asked about each frame get measured. Lags a frame or two behind</summary>
    /// <returns>How much of the body is under the fluid, from 0 to 1</returns>
    internal float SubmergedFraction(int id)
    {
        CheckBodyId(id);
        submergedWanted.Add(id);

        int body = bodies.inspectorIndices.IndexOf(id);
        RigidBodyProperties3D properties = bodies.properties[body];

        // Bodies may have been added or removed since these were read back
        if (submergedUps == null || boundaryWet == null || body >= submergedUps.Length || properties.start + properties.count > boundaryWet.Length)
            return 0;

        return RigidBodies3D.SubmergedFraction(bodies, body, ((float4)submergedUps[body]).xyz, boundaryWet);
    }

    /// <summary>The body slot of a scale. Throws if the scale isn't placed</summary>
    internal int ScaleSlot(int scale)
    {
        if (scale < 0 || scale >= scaleSlots.Length || scaleSlots[scale] < 0)
            throw new ArgumentException($"There is no scale {scale}.", nameof(scale));

        return scaleSlots[scale];
    }

    /// <summary>Whether the body with this id is a placed scale</summary>
    internal bool IsScale(int id) => Array.IndexOf(scaleSlots, id) >= 0;

    /// <summary>Whether there's a body with this id</summary>
    internal bool HasBody(int id) => id >= 0 && id < settings.bodies.Length && !settings.bodies[id].IsEmpty;

    /// <summary>Throws if there's no body with this id</summary>
    internal void CheckBodyId(int id)
    {
        if (!HasBody(id))
            throw new ArgumentException($"There is no rigid body with id {id}.", nameof(id));
    }

    /// <summary>Copies the bodies' current positions back from the GPU</summary>
    private void ReadBodyStates()
    {
        if (numBodies == 0) return;

        bodies.states.Clear();
        bodies.states.AddRange(Buffers["BodyStates"].Read<RigidBodyState3D>());
    }

    /// <summary>Recreates the body buffers after a body is added, removed or reshaped</summary>
    private void RebuildBodies()
    {
        // Old buffers are released next frame, since this frame's draws may still use them
        List<ComputeBuffer> previous = Buffers.Values.ToList();
        RigidBodies3D.CreateBuffers(Buffers, bodies, SP.NumCells);
        replacedBuffers.AddRange(previous.Except(Buffers.Values));

        numBodies = bodies.NumBodies;
        numBoundaryParticles = bodies.NumBoundaryParticles;
        boundaryThreadGroups = compute.GetThreadGroups(0, numBoundaryParticles);
        SetBuffers();
        UpdateComputeSettings();

        if (numBodies > 0)
        {
            // Places the boundary particles where the bodies are now
            Dispatch("PlaceBoundaryParticles", boundaryThreadGroups);
            BuildBoundaryGrid();
            Dispatch("CalculateBoundaryVolumes", boundaryThreadGroups);

            // Pushes fluid out of any new body
            Dispatch("ResolveBodyCollisions", threadGroups);
        }
    }

    #region Buffer helpers
    /// <summary>Sends the settings that can change while running to the GPU</summary>
    private void UpdateComputeSettings()
    {
        compute.SetFloat("interactionRadius", settings.interactionRadius);
        compute.SetFloat("interactionRadiusSq", settings.interactionRadius * settings.interactionRadius);
        compute.SetFloat("gravity", settings.gravity);
        compute.SetFloat("collisionDamp", settings.collisionDamping);

        if (settings.solverIterations < 1)
            Debug.LogWarning($"Simulation manager: solverIterations is {settings.solverIterations}, nothing will keep the fluid from compressing");

        // Each particle stands for one spawn-spacing cube of fluid
        float h = settings.interactionRadius;
        float particleVolume = FluidMath3D.ParticleVolume(spawn.Spacing);
        compute.SetFloat("particleVolume", particleVolume);
        compute.SetFloat("particleMass", settings.restDensity * particleVolume);
        compute.SetFloat("restSpacing", spawn.Spacing);
        compute.SetFloat("relaxation", settings.relaxation);
        compute.SetFloat("artificialPressure", settings.artificialPressure);
        compute.SetFloat("poly6Factor", FluidMath3D.Poly6Factor(h));
        compute.SetFloat("spikyGradFactor", FluidMath3D.SpikyGradientFactor(h));
        compute.SetFloat("cohesion", settings.cohesion);
        compute.SetFloat("cohesionFactor", FluidMath3D.CohesionFactor(h));
        compute.SetFloat("wetDistanceSq", math.square(wetDistance * spawn.Spacing));

        compute.SetFloat("viscosity", settings.viscosity);

        if (numBodies > 0)
        {
            if (settings.boundaryFriction <= 0)
                Debug.LogWarning($"Simulation manager: boundaryFriction is {settings.boundaryFriction}, fluid particles won't be slowed near the rigid bodies and may tunnel through them");

            RigidBodies3D.UpdateMasses(bodies, settings.bodies, Buffers["BodyProperties"]);
        }

        compute.SetFloat("boundaryFriction", settings.boundaryFriction);
        compute.SetFloat("bodyFriction", settings.bodyFriction);

        compute.SetInt("numBoundaryParticles", numBoundaryParticles);
        compute.SetInt("numBodies", numBodies);
    }

    /// <summary>Sends the settings that only change on setup to the GPU</summary>
    private void SetComputeSettings()
    {
        compute.SetInt("numParticles", numParticles);
        UpdateComputeSettings();

        Tank tank = Tank;
        float3 innerHalfSize = tank.innerHalfSize;
        compute.SetVector("realHalfBoundSize", new Vector4(innerHalfSize.x, innerHalfSize.y, innerHalfSize.z));
        compute.SetFloat("particleRadius", particleRadius);
        compute.SetVector("historyHalfSize", new Vector4(tank.halfSize.x, tank.halfSize.y, tank.halfSize.z));

        compute.SetInt("numCells", SP.NumCells);
        compute.SetVector("offset", new(SP.offset.x, SP.offset.y, SP.offset.z, 0));
        compute.SetFloat("cellLength", SP.length);
        compute.SetInt("columns", SP.columns);
        compute.SetInt("rows", SP.rows);
        compute.SetInt("layers", SP.layers);
    }

    /// <summary>Binds every buffer to every kernel used so far. The rest get them when first used</summary>
    private void SetBuffers() => compute.SetBuffers(kernelIDs.Values, Buffers);

    /// <summary>A kernel's id. Binds every buffer to it the first time</summary>
    private int Kernel(string name)
    {
        if (kernelIDs.TryGetValue(name, out int id)) return id;

        id = compute.FindKernel(name);
        kernelIDs[name] = id;
        compute.SetBuffers(new[] { id }, Buffers);
        return id;
    }

    /// <summary>Creates every GPU buffer for the fluid and the bodies</summary>
    private void CreateBuffers(float4[] positions)
    {
        if (numParticles == 0)
            Debug.LogWarning("Simulation manager: there are 0 particles. Creating non-existant buffers.");

        Buffers["Positions"] = ComputeHelper.CreateBuffer(positions);
        Buffers["PrevPositions"] = ComputeHelper.CreateBuffer<float4>(numParticles);
        Buffers["Velocities"] = ComputeHelper.CreateBuffer<float4>(numParticles);
        Buffers["SmoothedVelocities"] = ComputeHelper.CreateBuffer<float4>(numParticles);

        Buffers["Densities"] = ComputeHelper.CreateBuffer<float>(numParticles);
        Buffers["Lambdas"] = ComputeHelper.CreateBuffer<float>(numParticles);
        Buffers["DeltaPositions"] = ComputeHelper.CreateBuffer<float4>(numParticles);

        Buffers["CellStart"] = ComputeHelper.CreateBuffer<uint>(SP.NumCells + 1);
        Buffers["ScanTemp"] = ComputeHelper.CreateBuffer<uint>(SP.NumCells + 1);
        Buffers["CellCursor"] = ComputeHelper.CreateBuffer<uint>(SP.NumCells + 1);
        Buffers["SortedPositions"] = ComputeHelper.CreateBuffer<float4>(numParticles);
        Buffers["SortedPrevPositions"] = ComputeHelper.CreateBuffer<float4>(numParticles);
        Buffers["SortedVelocities"] = ComputeHelper.CreateBuffer<float4>(numParticles);

        Buffers["DepthColumnSums"] = ComputeHelper.CreateBuffer<float>(DepthMeters.MaxMeters);

        Buffers["PackedPositions"] = ComputeHelper.CreateBuffer<uint2>(numParticles);
        Buffers["LivePositions"] = ComputeHelper.CreateBuffer<float4>(numParticles);
        Buffers["LiveVelocities"] = ComputeHelper.CreateBuffer<float4>(numParticles);

        RigidBodies3D.CreateBuffers(Buffers, bodies, SP.NumCells);
    }

    /// <summary>Releases every GPU buffer</summary>
    private void ReleaseBuffers()
    {
        ComputeHelper.Release(Buffers.Values.Concat(replacedBuffers));

        replacedBuffers.Clear();
    }

    private void OnDestroy()
    {
        ReleaseBuffers();
        markerBuffer?.Release();
    }

#if UNITY_EDITOR
    private void OnEnable()
    {
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += ReleaseBuffers;
    }

    private void OnDisable()
    {
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= ReleaseBuffers;
    }
#endif

    #endregion
}