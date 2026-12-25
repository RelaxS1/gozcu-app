using Gozcu.Core;
using Xunit;

namespace Gozcu.Core.Tests;

public class AutoUpdateTests
{
    [Theory]
    [InlineData(0, 30, false, false)]       // yeni indi, kullanıcı çalışıyor
    [InlineData(0, 60, false, true)]        // 1 dk dokunulmadı
    [InlineData(900, 3, false, false)]      // tam yazarken değil
    [InlineData(900, 5, false, true)]       // 15 dk bekledi, 5 sn ara
    [InlineData(3600, 0, false, true)]      // 1 saat: artık zorunlu
    [InlineData(3600, 3600, true, false)]   // form açık
    [InlineData(7200, 60, true, false)]
    [InlineData(7200, 600, true, true)]     // açık unutulmuş form sonsuza dek durduramaz
    public void InstallsOnlyWhenNotInTheMiddleOfWork(int waited, int idle, bool busy, bool expected) =>
        Assert.Equal(expected, AutoUpdate.MayInstall(TimeSpan.FromSeconds(waited), TimeSpan.FromSeconds(idle), busy));

    [Fact] public void FailingPackageDoesNotLoop()
    {
        var now = DateTimeOffset.Now;
        Assert.True(AutoUpdate.AttemptAllowed("3.6.0", null, 0, default, now));
        Assert.True(AutoUpdate.AttemptAllowed("3.6.0", "3.6.0", 1, now, now));
        Assert.False(AutoUpdate.AttemptAllowed("3.6.0", "3.6.0", 2, now.AddHours(-1), now));
        Assert.True(AutoUpdate.AttemptAllowed("3.6.0", "3.6.0", 2, now.AddHours(-6), now));
        Assert.True(AutoUpdate.AttemptAllowed("3.6.1", "3.6.0", 2, now, now));
    }
}
