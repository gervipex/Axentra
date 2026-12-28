using System.Reflection;
using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>El Programador de tareas de Windows, sin abrir schtasks.exe para cada pregunta.</summary>
internal static class TaskScheduler
{
    private static object? Call(object on, string name, params object?[] with) => on.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, on, with);

    private static object Root()
    {
        var service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
        Call(service, "Connect");
        return Call(service, "GetFolder", @"\")!;
    }

    /// <summary>null si la tarea no existe o no se puede leer.</summary>
    public static bool? IsEnabled(string path) => Try(() =>
    {
        var task = Call(Root(), "GetTask", path)!;
        return (bool?)task.GetType().InvokeMember("Enabled", BindingFlags.GetProperty, null, task, null);
    });

    /// <summary>Crea la tarea o la cambia. false si este PC no deja.</summary>
    public static bool Register(string name, string xml)
    {
        const int createOrUpdate = 6, asThisUser = 3;
        return Try<bool>(() => { Call(Root(), "RegisterTask", name, xml, createOrUpdate, null, null, asThisUser, null); return true; }) == true;
    }

    public static void Delete(string name) => Try<bool>(() => { Call(Root(), "DeleteTask", name, 0); return true; });

    private static T? Try<T>(Func<T?> action) where T : struct
    {
        try { return action(); }
        catch (Exception e) when (e is TargetInvocationException or COMException or IOException or UnauthorizedAccessException or TypeLoadException or MissingMethodException or PlatformNotSupportedException or NotSupportedException or NotImplementedException) { return null; }
    }
}

/// <summary>
/// Abre algo al entrar en Windows sin la espera que Windows pone a los programas de inicio.
/// Cualquiera puede crear una tarea así para su propia cuenta, sin permisos de administrador.
/// </summary>
public static class LogonTask
{
    public static bool Set(string name, string program, string arguments) => TaskScheduler.Register(name, Describe(program, arguments, $@"{Environment.UserDomainName}\{Environment.UserName}"));
    /// <summary>Lo abre cuando Windows apunta que ese programa se ha cerrado de golpe. Así no hace falta tener nada abierto vigilándolo.</summary>
    public static bool SetAfterCrash(string name, string program, string arguments) => TaskScheduler.Register(name, DescribeAfterCrash(program, arguments, $@"{Environment.UserDomainName}\{Environment.UserName}"));
    public static void Remove(string name) => TaskScheduler.Delete(name);
    public static bool Exists(string name) => TaskScheduler.IsEnabled(name) is not null;

    // Sin límite de tiempo, también con batería y con prioridad normal: las tareas nacen con menos y saldría más tarde.
    public static string Describe(string program, string arguments, string user) =>
        Describe(program, arguments, user, "Abre el dock, el lanzador y las teclas de Axentra al entrar en Windows.", $"<LogonTrigger><UserId>{Safe(user)}</UserId></LogonTrigger>");

    public static string DescribeAfterCrash(string program, string arguments, string user)
    {
        // El aviso 1000 es el de «dejó de funcionar»; su primer dato es el nombre del archivo.
        var query = $"<QueryList><Query Id='0' Path='Application'><Select Path='Application'>*[System[Provider[@Name='Application Error'] and EventID=1000]] and *[EventData[Data='{program[(program.LastIndexOf('\\') + 1)..]}']]</Select></Query></QueryList>";
        return Describe(program, arguments, user, "Vuelve a abrir la barra de Axentra si se cierra por un fallo.", $"<EventTrigger><Subscription>{Safe(query)}</Subscription></EventTrigger>", instances: "Parallel"); // el que falla puede seguir ahí un momento
    }

    private static string Safe(string text) => System.Security.SecurityElement.Escape(text);

    private static string Describe(string program, string arguments, string user, string about, string trigger, string instances = "IgnoreNew")
    {
        return $"""
            <?xml version="1.0"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Author>Axentra</Author><Description>{Safe(about)}</Description></RegistrationInfo>
              <Triggers>{trigger}</Triggers>
              <Principals><Principal id="Author"><UserId>{Safe(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>{instances}</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author"><Exec><Command>{Safe(program)}</Command><Arguments>{Safe(arguments)}</Arguments></Exec></Actions>
            </Task>
            """;
    }
}
