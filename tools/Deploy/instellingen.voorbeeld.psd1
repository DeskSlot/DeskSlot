# Voorbeeld van een instellingenbestand voor Install-DeskSlot.ps1 (-SettingsFile).
# Vul de waarden in Kladblok in, sla op als instellingen.psd1 naast het script, en start:
#   powershell -ExecutionPolicy Bypass -File .\Install-DeskSlot.ps1 -SettingsFile .\instellingen.psd1
# Laat een regel leeg ('') als het script ernaar mag vragen. Nooit een wachtwoord in dit bestand.
@{
    Package               = '.\deskslot-<versie>-<commit>.zip'
    ProgramFolder         = 'D:\DeskSlot\app'
    HostName              = 'deskslot.example.nl'
    CertificateThumbprint = ''
    AppPoolIdentity       = 'VOORBEELD\svc-deskslot'
    AdminNetwork          = '192.0.2.0/24'
    AdminUser             = 'beheer-nood'
}
