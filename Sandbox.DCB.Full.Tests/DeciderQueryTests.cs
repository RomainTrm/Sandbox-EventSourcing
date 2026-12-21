using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Full.Tests;

/// <summary>
/// A decider lists its event types twice: in its union, which the loaded events are deserialized into, and in the items
/// of <c>BuildQuery()</c>. These tests check that both agree, for every decider of the assembly.
/// </summary>
public class DeciderQueryTests
{
    private static readonly JsonSerializerOptions Metadata = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    public static TheoryData<Type> Deciders => new(
        typeof(IDecider<,>).Assembly.GetTypes().Where(type => type is { IsClass: true, IsAbstract: false } && DeciderInterface(type) is not null));

    [Theory]
    [MemberData(nameof(Deciders))]
    public void BuildQuery_ListsExactlyTheCasesOfTheUnion(Type deciderType)
    {
        var deciderInterface = DeciderInterface(deciderType)!;
        var buildQuery = deciderInterface.GetMethod(nameof(IDecider<,>.BuildQuery))!;
        var items = (IReadOnlyList<EventStore.QueryItem>)buildQuery.Invoke(Sample(deciderType), null)!;

        var queried = items.SelectMany(item => item.Types).ToHashSet();
        var union = Metadata.GetTypeInfo(deciderInterface.GetGenericArguments()[0]).UnionCases
            .Select(unionCase => unionCase.CaseType)
            .ToHashSet();

        Assert.True(items.All(item => item.Types.Count > 0), $"{deciderType.Name} has a query item without types: it would load events of any type.");
        AssertNone(queried.Except(union), $"{deciderType.Name} queries types that its union doesn't list");
        AssertNone(union.Except(queried), $"{deciderType.Name} has union cases that BuildQuery doesn't ask for");
    }

    private static void AssertNone(IEnumerable<Type> types, string message)
    {
        var names = types.Select(type => type.Name).ToList();
        Assert.True(names.Count == 0, $"{message}: {string.Join(", ", names)}.");
    }

    private static Type? DeciderInterface(Type type) =>
        type.GetInterfaces().SingleOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDecider<,>));

    /// <summary>
    /// Builds a value of any type a decider or its command depends on. The values don't matter, but a list has one
    /// element, so that a query item built for each element exists.
    /// </summary>
    private static object Sample(Type type)
    {
        if (type == typeof(string)) return "sample";
        if (type == typeof(IItemIdFactory)) return new GuidItemIdFactory();
        if (type.IsValueType) return Activator.CreateInstance(type)!;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            var list = (System.Collections.IList)Activator.CreateInstance(type)!;
            list.Add(Sample(type.GetGenericArguments()[0]));
            return list;
        }

        return type is { IsAbstract: false, IsInterface: false } && type.GetConstructors() is [var constructor]
            ? constructor.Invoke(constructor.GetParameters().Select(parameter => Sample(parameter.ParameterType)).ToArray())
            : throw new NotSupportedException($"Don't know how to build a sample {type}: add a case to {nameof(Sample)}.");
    }
}
