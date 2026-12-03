namespace BearDoIP.Modules;

// Simulation only: no UDS transport, no CAN bytes, no ECU authorization implementation.
// States and synthetic outcomes are independent of captured OEM payloads.
public enum ScrSimScenario { Success, Negative, Timeout, LostLink, StopUnconfirmed }
public enum ScrSimState { Idle, Session, Authorization, Start, Pending, Evaluate, Completed, Abort, Failed, Cancelled, Unknown }
public sealed record ScrSimEvent(int Step, ScrSimState State, string Detail, double? Pressure = null);
public sealed record ScrSimResult(ScrSimState State, int Passed, bool StopConfirmed);
public sealed class ScrSimulationEngine
{
    public static IReadOnlyList<string> Labels { get; } = Array.AsReadOnly(new[]{
        "Reducere presiune", "Comandă dozator 1", "Comandă dozator 2",
        "Verificare cantitate dozată 1", "Verificare cantitate dozată 2"});
    public async Task<ScrSimResult> RunAsync(ScrSimScenario scenario, int failureStep,
        bool confirmed, Action<ScrSimEvent> emit, CancellationToken ct, int delayMs = 100)
    {
        if(!confirmed) throw new InvalidOperationException("Confirmarea simulării este obligatorie.");
        if(failureStep<1 || failureStep>5 || delayMs<0 || delayMs>1000) throw new ArgumentOutOfRangeException();
        int step=0,passed=0;
        async Task Tick()=>await Task.Delay(delayMs,ct);
        ScrSimResult Abort(ScrSimState end,string reason)
        {
            emit(new(step,ScrSimState.Abort,reason));
            bool known=scenario is not (ScrSimScenario.LostLink or ScrSimScenario.StopUnconfirmed);
            var result=known?end:ScrSimState.Unknown;
            emit(new(step,result,known?"SIM: oprire confirmată de simulator":"SIM: oprire neconfirmată; stare necunoscută"));
            return new(result,passed,known);
        }
        try
        {
            ct.ThrowIfCancellationRequested();
            emit(new(0,ScrSimState.Session,"SIM: sesiune"));await Tick();
            emit(new(0,ScrSimState.Authorization,"SIM: autorizare fictivă, fără chei"));await Tick();
            for(step=1;step<=5;step++)
            {
                ct.ThrowIfCancellationRequested();
                emit(new(step,ScrSimState.Start,"SIM: început"));await Tick();
                for(int p=0;p<6;p++)
                {
                    ct.ThrowIfCancellationRequested();
                    emit(new(step,ScrSimState.Pending,"SIM: rezultat în așteptare",step==1?Math.Max(0,6.8-p*1.36):Math.Min(6.8,p*1.7)));
                    await Tick();
                }
                if(step==failureStep && scenario!=ScrSimScenario.Success)
                    return Abort(ScrSimState.Failed,scenario switch{
                        ScrSimScenario.Negative=>"SIM: răspuns negativ",ScrSimScenario.Timeout=>"SIM: timeout",
                        ScrSimScenario.LostLink=>"SIM: comunicație pierdută",_=>"SIM: confirmare oprire absentă"});
                ct.ThrowIfCancellationRequested();
                emit(new(step,ScrSimState.Evaluate,"SIM: criteriu fictiv îndeplinit"));
                passed++;
                emit(new(step,ScrSimState.Completed,"SIM: etapă reușită"));
            }
            return new(ScrSimState.Completed,passed,false);
        }
        catch(OperationCanceledException) { return Abort(ScrSimState.Cancelled,"SIM: anulare operator"); }
    }
}

public static class ScrSimulationTests
{
    public static async Task Run(Action<bool,string> check)
    {
        var e=new ScrSimulationEngine();var events=new List<ScrSimEvent>();
        var ok=await e.RunAsync(ScrSimScenario.Success,3,true,events.Add,CancellationToken.None,0);
        check(ok.State==ScrSimState.Completed && ok.Passed==5 && events.Count(x=>x.State==ScrSimState.Completed)==5,"SCR SIM five stages");
        foreach(var scenario in new[]{ScrSimScenario.Negative,ScrSimScenario.Timeout,ScrSimScenario.LostLink,ScrSimScenario.StopUnconfirmed})
        {
            events.Clear();var bad=await e.RunAsync(scenario,3,true,events.Add,CancellationToken.None,0);
            check(bad.Passed==2 && !events.Any(x=>x.Step>3) && bad.StopConfirmed==(scenario is ScrSimScenario.Negative or ScrSimScenario.Timeout),"SCR SIM stops: "+scenario);
            check(bad.State==(bad.StopConfirmed?ScrSimState.Failed:ScrSimState.Unknown),"SCR SIM stop status: "+scenario);
        }
        using var cts=new CancellationTokenSource();
        var stopped=await e.RunAsync(ScrSimScenario.Success,3,true,x=>{if(x.Step==2 && x.State==ScrSimState.Pending)cts.Cancel();},cts.Token,0);
        check(stopped.State==ScrSimState.Cancelled && stopped.Passed==1,"SCR SIM cancellation");
        try { await e.RunAsync(ScrSimScenario.Success,3,false,_=>{},CancellationToken.None,0); throw new Exception("confirmation missing"); }
        catch(InvalidOperationException){check(true,"SCR SIM requires confirmation");}
    }
}
