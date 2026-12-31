private void Lock_Click(object sender, RoutedEventArgs e) => _ = DoorBurstAsync("INCHIDERE", 0x08);

    private void Unlock_Click(object sender, RoutedEventArgs e) => _ = DoorBurstAsync("DESCUIERE", 0x07);

    /// <summary>Tren ca la Xentry, trimis de pe alt fir. Porneste singur inregistratorul daca nu ruleaza.</summary>
    private async Task DoorBurstAsync(string name, byte dir)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        if (!_unlocked) { Append("Sesiunea nu e deblocata — apasa Conectare directa la EZS."); return; }
        StartRecorder(s);
        BtnLock.IsEnabled = BtnUnlock.IsEnabled = false;
        var ct = CancellationToken.None;
        var log = new Action<string>(t =>
        {
            ToFile("TX " + t);
            Dispatcher.InvokeAsync(() => Append("→ " + t));
        });
        try
        {
            Append($"— {name}: 40 perechi 4AF+2C0 la 500 ms —");
            for (var i = 0; i < 40; i++)
            {
                var bg = await WaitFrameAsync(s, 0x2C0, 1200, ct);
                var b2 = bg is { Length: > 2 } ? bg[2] : (byte)0x55;
                var txt = $"0x04AF 0F 05 00 3F\n0x02C0 00 80 {b2:X2} {dir:X2} {(i % 7):X2} 00 00 00";
                await Task.Run(async () => await CanFrames.SendAsync(s, CanFrames.Parse(txt), Req, 15, log, ct));
                if (i % 5 == 4) Append($"  {i + 1}/40");
                await Task.Delay(350);
            }
            Append($"— {name}: tren terminat —");
        }
        catch (Exception ex) { Append("Eroare: " + ex.Message); }
        finally { BtnLock.IsEnabled = BtnUnlock.IsEnabled = true; }
    }
