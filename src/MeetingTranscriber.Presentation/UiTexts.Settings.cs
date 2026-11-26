namespace MeetingTranscriber.Presentation;

public static partial class UiTexts
{
    public static UiText GetStarted { get; } = new("Primeros pasos", "Get started");

    public static UiText Start { get; } = new("Empezar", "Start");

    public static UiText You { get; } = new("Tú", "You");

    public static UiText Folder { get; } = new("Carpeta", "Folder");

    public static UiText App { get; } = new("Aplicación", "App");

    public static UiText Theme { get; } = new("Tema", "Theme");

    public static UiText ThemeSystem { get; } = new("Sistema", "System");

    public static UiText ThemeLight { get; } = new("Claro", "Light");

    public static UiText ThemeDark { get; } = new("Oscuro", "Dark");

    public static UiText TheThemeWasNotRemembered { get; } = new(
        "No se pudo recordar el tema; la próxima vez se abrirá con el de Windows.",
        "The theme could not be remembered; next time it opens in Windows' theme.");

    public static UiText OnYourClaudePlan { get; } =
        new("Con tu plan de Claude", "On your Claude plan");

    public static UiText Effort { get; } = new("Esfuerzo", "Effort");

    public static UiText EffortHigh { get; } = new("Alto", "High");

    public static UiText EffortMedium { get; } = new("Medio", "Medium");

    public static UiText EffortLow { get; } = new("Bajo", "Low");

    public static UiText Test { get; } = new("Probar", "Test");

    public static UiText ClaudeCodeAnswers { get; } = new("Funciona", "Works");

    public static UiText SummaryModelSonnet { get; } = new("Sonnet", "Sonnet");

    public static UiText SummaryModelOpus { get; } = new("Opus", "Opus");

    public static UiText SummaryModelHaiku { get; } = new("Haiku", "Haiku");

    public static UiText SummaryModelFable { get; } = new("Fable", "Fable");

    public static UiText TheSettingSaysNothingUsable { get; } = new(
        "El archivo que dice dónde están las reuniones no dice nada usable: {0}. No se graba "
        + "hasta resolverlo.",
        "The file that says where the meetings are kept says nothing usable: {0}. Nothing is "
        + "recorded until that is settled.");

    public static UiText TheCorpusFolderDidNotAnswer { get; } = new(
        "La carpeta {0} no responde: no está, o este usuario no puede leerla.",
        "The folder {0} does not answer: it is not there, or this user may not read it.");

    public static UiText ThereIsNoCorpusInThatFolder { get; } = new(
        "No hay reuniones en {0}. Esa ruta puede haber dejado de llegar a donde estaban.",
        "There are no meetings in {0}. That path may no longer reach where they were.");

    public static UiText TheCorpusFolderGoesWhenThePackageDoes { get; } = new(
        "{0} se borra al desinstalar la aplicación, con las respuestas ya pagadas.",
        "{0} goes when the application is uninstalled, with the responses already paid for.");

    public static UiText TheFolderPickerDidNotOpen { get; } = new(
        "Windows no abrió el selector de carpetas.", "Windows did not open the folder picker.");

    public static UiText WhatTheFolderKeeps { get; } = new(
        "Aquí se guardan tus reuniones: audio, transcripciones y resúmenes.",
        "Your meetings are kept here: audio, transcripts and summaries.");

    public static UiText TheMeetingsMoveTo { get; } = new(
        "Mover las reuniones a {0}", "Move the meetings to {0}");

    public static UiText RemoveTheOldCopy { get; } = new("Borrar la copia anterior", "Delete the old copy");

    public static UiText Move { get; } = new("Mover", "Move");

    public static UiText Moving { get; } = new("Moviendo…", "Moving…");

    public static UiText TheFolderIsNotEmpty { get; } = new(
        "La carpeta no está vacía.", "The folder is not empty.");

    public static UiText ThatFolderGoesOnUninstall { get; } = new(
        "Esa carpeta se borra al desinstalar.", "That folder is deleted on uninstall.");

    public static UiText OneFolderIsInsideTheOther { get; } = new(
        "Una carpeta está dentro de la otra.", "One folder is inside the other.");

    public static UiText WorkMustFinishFirst { get; } = new(
        "Hay trabajo en curso; espere a que termine.", "Work is under way; wait for it to finish.");

    public static UiText ARecordingIsWaitingToBeDecided { get; } = new(
        "Hay una grabación sin decidir.", "A recording is waiting to be decided.");

    public static UiText AMeetingIsBeingRecorded { get; } = new(
        "Hay una reunión en curso; termina de grabarla antes de mover las reuniones.",
        "A meeting is being recorded; finish it before moving the meetings.");

    public static UiText TheMeetingsCouldNotBeMoved { get; } = new(
        "No se pudieron mover las reuniones: {0}", "The meetings could not be moved: {0}");

    public static UiText TheOldCopyWasNotRemoved { get; } = new(
        "No se borró la copia anterior.", "The old copy was not deleted.");

    public static UiText WhoIsUsingTheApplication { get; } = new("Tu nombre", "Your name");

    public static UiText WhoIsUsingThisIsKept { get; } = new(
        "Listo: tu voz en el micrófono se lee «{0}».",
        "Done: your voice on the microphone reads ‘{0}’.");

    public static UiText WhoIsUsingThisWasNotKept { get; } = new(
        "No se pudo guardar tu nombre.", "Your name could not be saved.");

    public static UiText WhenARecordingEnds { get; } = new("Después de grabar", "After recording");

    public static UiText TranscribeItAndSummariseIt { get; } =
        new("Transcribir y resumir", "Transcribe and summarise");

    public static UiText OnlyTranscribeIt { get; } = new("Solo transcribir", "Transcribe only");

    public static UiText DoNothingWhenItEnds { get; } = new("Nada", "Do nothing");

    public static UiText TranscribeWith { get; } = new("Transcribir con", "Transcribe with");

    public static UiText SummariseWith { get; } = new("Resumir con", "Summarise with");

    public static UiText TheEngineThatSummarises { get; } = new("Claude", "Claude");

    public static UiText DeepgramKeyHeader { get; } = new("Clave de Deepgram", "Deepgram key");

    public static UiText ADeepgramKeyIsKept { get; } = new("Guardada", "Saved");

    public static UiText NoDeepgramKeyIsKept { get; } = new("Sin clave", "No key");

    public static UiText WhetherADeepgramKeyIsKeptIsUnknown { get; } = new(
        "Windows no dijo si hay clave", "Windows would not say if there is a key");

    public static UiText SaveTheDeepgramKey { get; } =
        new("Guardar la clave de Deepgram", "Save the Deepgram key");

    public static UiText RemoveTheDeepgramKey { get; } =
        new("Quitar la clave de Deepgram de esta máquina", "Remove the Deepgram key from this machine");

    public static UiText TheDeepgramKeyWasNotRemoved { get; } = new(
        "No se quitó: Windows no dejó quitar la clave.",
        "Not removed: Windows would not take the key off.");

    public static UiText ThatIsNotADeepgramKey { get; } = new(
        "No se guardó: la clave está vacía.", "Not saved: the key is empty.");

    public static UiText ThisMachineWouldNotKeepTheKey { get; } = new(
        "No se guardó: esta máquina no aceptó la clave.",
        "Not saved: this machine would not take the key.");

    public static UiText ClaudeCodeIsNotOnThisMachine { get; } = new(
        "Claude Code no está en esta máquina.", "Claude Code is not on this machine.");

    public static UiText ClaudeCodeDidNotAnswer { get; } = new(
        "Claude Code no respondió: {0}", "Claude Code did not answer: {0}");

    public static UiText TheFilePickerDidNotOpen { get; } = new(
        "Windows no abrió el selector de archivos.", "Windows did not open the file picker.");

    public static UiText ChangeWhereTheCorpusIsKept { get; } =
        new("Cambiar la carpeta de reuniones", "Change the meetings folder");

    public static UiText ChangeWhereClaudeCodeIs { get; } =
        new("Cambiar dónde está Claude Code", "Change where Claude Code is");

    public static UiText ExportsAudio { get; } = new("Audio", "Audio");

    public static UiText ExportsTranscripts { get; } = new("Transcripciones", "Transcripts");

    public static UiText ExportsSummaries { get; } = new("Resúmenes", "Summaries");

    public static UiText ExportsHandCorrections { get; } =
        new("Correcciones a mano", "Corrections by hand");

    public static UiText Export { get; } = new("Exportar", "Export");

    public static UiText ExportTheCorpusToAFolder { get; } =
        new("Exportar las reuniones a una carpeta", "Export the meetings to a folder");

    public static UiText WhatAnExportIsFor { get; } = new(
        "Guarda el audio en WAV y las transcripciones en una carpeta, por ejemplo para pasarlas a otra PC.",
        "Saves the audio as WAV and the transcripts to a folder, for instance to move them to another PC.");

    public static UiText LastExport { get; } =
        new("Última exportación: {0}, en {1}", "Last export: {0}, into {1}");

    public static UiText OneFileWasNotThere { get; } = new(
        "1 archivo no estaba en el disco y quedó fuera; está nombrado en {0}.",
        "1 file was not on the disk and was left out; it is named in {0}.");

    public static UiText SomeFilesWereNotThere { get; } = new(
        "{0} archivos no estaban en el disco y quedaron fuera; están nombrados en {1}.",
        "{0} files were not on the disk and were left out; they are named in {1}.");
}
