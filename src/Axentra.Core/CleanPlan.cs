namespace Axentra.Core;

/// <summary>Cada cuánto se limpia solo, y cómo fue la última vez.</summary>
public sealed class CleanPlan
{
    public const string Never = "nunca", Weekly = "semana", Monthly = "mes";

    public string Every { get; set; } = Never;
    public DateTime? Last { get; set; }
    public long Freed { get; set; }
    /// <summary>Le tocaba en mitad de un juego: se hace al terminar.</summary>
    public bool IsOwed { get; set; }

    /// <summary>Solo lo recomendado que se puede borrar sin permisos. La papelera no: puede haber algo que se quiera recuperar.</summary>
    public static IReadOnlyList<CleanTarget> Targets { get; } = [.. CleanCatalog.All.Where(t => t is { SelectedByDefault: true, NeedsAdmin: false, IsRecycleBin: false, Service: null })];

    /// <summary>La limpia Windows a su hora, o al encender el PC si estaba apagado.</summary>
    public static CleanResult Run(Action<CleanTarget, CleanResult> done)
    {
        long bytes = 0;
        int files = 0, skipped = 0;
        foreach (var target in Targets.Where(t => Cleaner.RunningBlocker(t) is null))
        {
            var result = Cleaner.Clean(target);
            done(target, result);
            (bytes, files, skipped) = (bytes + result.Bytes, files + result.Files, skipped + result.Skipped);
        }
        return new(bytes, files, skipped);
    }
}

/// <summary>La tarea de Windows que abre Axentra para limpiar. Así no hace falta tener nada abierto esperando.</summary>
public static class CleanTask
{
    public static bool Set(string name, string program, string arguments, string every, DateTime from) =>
        TaskScheduler.Register(name, Describe(program, arguments, $@"{Environment.UserDomainName}\{Environment.UserName}", every == CleanPlan.Monthly ? 4 : 1, from));

    public static string Describe(string program, string arguments, string user, int weeks, DateTime from)
    {
        static string Safe(string text) => System.Security.SecurityElement.Escape(text);
        // A mediodía es cuando es más fácil que el PC esté encendido.
        return $"""
            <?xml version="1.0"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Author>Axentra</Author><Description>Borra los archivos temporales que se pueden borrar sin riesgo.</Description></RegistrationInfo>
              <Triggers><CalendarTrigger><StartBoundary>{from.Date.AddHours(12):yyyy-MM-dd'T'HH:mm:ss}</StartBoundary><ScheduleByWeek><WeeksInterval>{weeks}</WeeksInterval><DaysOfWeek><{from.DayOfWeek} /></DaysOfWeek></ScheduleByWeek></CalendarTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{Safe(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <StartWhenAvailable>true</StartWhenAvailable>
                <ExecutionTimeLimit>PT1H</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author"><Exec><Command>{Safe(program)}</Command><Arguments>{Safe(arguments)}</Arguments></Exec></Actions>
            </Task>
            """;
    }
}
