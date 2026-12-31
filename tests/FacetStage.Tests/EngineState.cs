using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BulletPhysics;
using FacetStage.Physics;

namespace FacetStage.Tests;

/// <summary>
/// All that is in the engine and in our classes around it, field by field, whatever they are called: so nothing can be forgotten when a state is put back. Left out is only what holds
/// for a single step, and the bodies of hidden models, which touch nothing.
/// </summary>
internal static class EngineState
{
    /// <summary>Written anew in each step before it is read.</summary>
    private static readonly HashSet<string> OfOneStep =
    [
        "PhysicsWorld._contacts", "PhysicsWorld._detectBuffer", "PhysicsWorld._frameKinStart", "PhysicsWorld._sortedManifolds", "PhysicsWorld._aabbScratch", "PhysicsWorld._seenScratch",
        "PhysicsWorld._deadScratch", "PhysicsWorld._sphereRadiusScratch", "PhysicsWorld._acceptThrScratch", "PhysicsWorld._pairA", "PhysicsWorld._pairB", "PhysicsWorld._pairCount",
        "PhysicsWorld._pairBuiltForCount", "PhysicsWorld.DebugContactCount", "PhysicsWorld.LastStepsRun",
    ];

    /// <returns>A text for each part, short enough to be compared, and with a name that says where a difference is.</returns>
    public static string Of(ProjectPhysics physics)
    {
        var world = physics.Models[0]!.World;
        var bodies = world.Bodies.Where(body => body.CollisionMask != 0 || !body.IsStaticOrKinematic).ToHashSet();
        var result = new StringBuilder();
        foreach (var body in bodies)
        {
            Add($"body {body.Index} {body.Name}", body);
        }

        // Sorted anew before each step.
        foreach (var joint in world.Joints.OrderBy(joint => joint.BodyA.Index).ThenBy(joint => joint.BodyB.Index).ThenBy(joint => joint.Name, StringComparer.Ordinal))
        {
            result.Append(CultureInfo.InvariantCulture, $"joint {joint.Name} {joint.BodyA.Index} {joint.BodyB.Index}\n");
        }

        foreach (var field in Fields(typeof(PhysicsWorld)).Where(field => field.Name is not ("Bodies" or "Joints" or "_manifolds") && !OfOneStep.Contains($"PhysicsWorld.{field.Name}")))
        {
            Add(field.Name, field.GetValue(world));
        }

        var kept = (Dictionary<long, PersistentManifold>)typeof(PhysicsWorld).GetField("_manifolds", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(world)!;
        foreach (var (key, manifold) in kept.OrderBy(entry => entry.Key))
        {
            result.Append(CultureInfo.InvariantCulture, $"contact {key} {manifold.BodyA.Index} {manifold.BodyB.Index}\n");
            manifold.Points.ForEach(point => Add($"contact {key}", point));
        }

        var space = typeof(ModelPhysics).GetField("_space", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(physics.Models[0])!;
        Add("pairs", ((PhysicsSpace)space).Order.Pairs.Select(pair => ((long)pair.First << 32) | (uint)pair.Second).ToArray());
        foreach (var (model, played) in physics.Models.Zip(physics.Project.Models))
        {
            if (played.Model.Visible)
            {
                Add($"before {played.Model.Data.Name}", typeof(ModelPhysics).GetField("_before", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(model));
            }
        }

        return result.ToString();

        void Add(string name, object? value)
        {
            var text = new StringBuilder();
            Write(text, value, 0);
            result.Append(name).Append(' ').Append(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).AsSpan(0, 16)).Append('\n');
        }
    }

    private static FieldInfo[] Fields(Type type) => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

    private static void Write(StringBuilder to, object? value, int depth)
    {
        Assert.InRange(depth, 0, 10);
        switch (value)
        {
            case null:
                to.Append("null;");
                break;
            case float number:
                to.Append(BitConverter.SingleToUInt32Bits(number)).Append(';');
                break;
            case double number:
                to.Append(BitConverter.DoubleToUInt64Bits(number)).Append(';');
                break;
            case string or bool or byte or ushort or int or long or Enum or Delegate:
                to.Append(CultureInfo.InvariantCulture, $"{value};");
                break;
            case IEnumerable list:
                foreach (var item in list)
                {
                    Write(to, item, depth + 1);
                }

                break;
            default:
                foreach (var field in Fields(value.GetType()))
                {
                    Write(to, field.GetValue(value), depth + 1);
                }

                break;
        }
    }
}
