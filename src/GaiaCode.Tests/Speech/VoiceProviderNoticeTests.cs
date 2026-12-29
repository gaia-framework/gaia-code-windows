using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Speech;

public sealed class VoiceProviderNoticeTests
{
    [Fact]
    public void OnlyTheKnownCreditNoticeIsShown()
    {
        const string message = "The voice provider is out of prepaid credits. Choose another provider in Speech settings.";
        Assert.Equal(message, VoiceCallViewModel.ProviderNotice(message));
        Assert.Equal(VoiceCallViewModel.ProviderNotice(null), VoiceCallViewModel.ProviderNotice(message + " raw details"));
    }
}
