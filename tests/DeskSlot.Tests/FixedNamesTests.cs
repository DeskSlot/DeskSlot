using DeskSlot.Data;
using DeskSlot.Data.Ews;

namespace DeskSlot.Tests;

/// <summary>
/// The fixed technical names. After the first installation they may never change: with another Data Protection name
/// or another purpose the stored secrets (SSO client secret, TOPdesk application password) become unreadable and all
/// sessions end; with another property name the app no longer finds its own appointments and drafts in the desk
/// mailbox, and creates appointments a second time. The values are written out here on purpose, so that a change in
/// the code makes this test fail.
/// </summary>
public class FixedNamesTests
{
    [Fact]
    public void The_data_protection_name_is_fixed() => Assert.Equal("DeskSlot", KeyStorage.ApplicationName);

    [Fact]
    public void The_purpose_of_the_secrets_is_fixed() => Assert.Equal("DeskSlot.Secrets.v1", SecretProtector.Purpose);

    [Fact]
    public void The_hidden_properties_in_exchange_are_fixed()
    {
        Assert.Equal("8f6b2c3e-5a71-4d2b-9c0e-7a3d1b5e4f20", EwsSoap.PropertySetId);
        Assert.Equal("DeskSlotReservationId", EwsSoap.ReservationProperty);
        Assert.Equal("DeskSlotDraft", EwsSoap.DraftProperty);
    }
}
