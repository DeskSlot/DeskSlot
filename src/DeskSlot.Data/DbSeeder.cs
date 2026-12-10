using DeskSlot.Core;

namespace DeskSlot.Data;

public static class DbSeeder
{
    /// <summary>
    /// Adds the example services to an empty database (after DatabaseMigrator), as not active: on a real first
    /// installation no user sees them until an administrator adapts them and sets them active. Safe to run on every start.
    /// </summary>
    public static void Seed(AppDbContext db)
    {
        if (db.Services.Any()) return;

        db.Services.AddRange(
            S(1, "Laptop vervangen", "Uitgifte 2021 en eerder", "laptop", "Neem je laptop, lader en inlogcode mee."),
            S(2, "Laptop vervangen", "Uitgifte 2022", "laptop", "Neem je laptop, lader en inlogcode mee."),
            S(3, "Telefoon vervangen", "Uitgifte 2021 en eerder", "phone", "Neem je telefoon, lader en pincode mee."),
            S(4, "Telefoon vervangen", "Uitgifte 2022", "phone", "Neem je telefoon, lader en pincode mee."),
            S(5, "Monitor vervangen", "Uitgifte 2021 en eerder", "monitor", "Neem je monitor en de bijbehorende kabels mee."),
            S(6, "Tablet vervangen", "Uitgifte 2021 en eerder", "tablet", "Neem je tablet, lader en pincode mee."));
        db.SaveChanges();
    }

    private static Service S(int sortOrder, string name, string subtitle, string icon, string instructions) => new()
    {
        SortOrder = sortOrder, Name = name, Subtitle = subtitle, Icon = icon, Instructions = RichText.FromPlainText(instructions),
        SlotMinutes = 25, ChangeDeadlineHours = 24, ReminderDays = 1, Active = false
    };
}
