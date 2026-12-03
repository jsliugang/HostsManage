using System.Reflection;
using System.Text;
using Xunit;

namespace HostsManage.Tests;

internal static class Program
{
    private static async Task<int> Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        var assembly = typeof(Program).Assembly;
        var testMethods = assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(method => method.GetCustomAttribute<FactAttribute>() is not null)
                .Select(method => (Type: type, Method: method)))
            .OrderBy(item => item.Type.Name)
            .ThenBy(item => item.Method.Name)
            .ToList();

        Console.WriteLine($"HostsManage smoke tests · {testMethods.Count} cases");
        Console.WriteLine(new string('-', 68));

        var passed = 0;
        var failed = 0;
        foreach (var (type, method) in testMethods)
        {
            var name = $"{type.Name}.{method.Name}";
            try
            {
                var instance = Activator.CreateInstance(type);
                var result = method.Invoke(instance, null);
                if (result is Task task)
                {
                    await task;
                }
                else if (result is ValueTask valueTask)
                {
                    await valueTask;
                }

                passed++;
                Console.WriteLine($"PASS  {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Exception actual = ex is TargetInvocationException tie && tie.InnerException is not null
                    ? tie.InnerException
                    : ex;
                Console.WriteLine($"FAIL  {name}");
                Console.WriteLine($"      {actual.GetType().Name}: {actual.Message}");
            }
        }

        Console.WriteLine(new string('-', 68));
        Console.WriteLine($"Result: {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
