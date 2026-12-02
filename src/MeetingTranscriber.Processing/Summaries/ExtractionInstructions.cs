namespace MeetingTranscriber.Processing.Summaries;

public static class ExtractionInstructions
{
    // The prompt's own version, recorded on every run; the shape it asks for is the schema's version.
    public const string Version = "2";

    public static string ToExtract { get; } = """
        You are given one meeting's transcript as meeting.json and the shape your answer must take as
        schema.md. Read nothing else: you have no tools.

        Answer with one JSON object in exactly the shape schema.md describes, and nothing before or after it.

        - Write the abstract, the title, the summary and every statement in the language the meeting was held in.
        - title is a short name for the meeting, a few words, the way a person would label it in a list.
        - The summary is what a person reads instead of the transcript, so it leaves nothing out that matters.
          Write it in Markdown, with a ### heading per section, in this order: the context and purpose of the
          meeting; then the discussion, with a #### heading per topic giving its key points and the arguments
          made for and against; then the risks raised. Leave a section out only when the meeting gave it
          nothing. Use - for lists and never a # or ## heading.
        - Name everything as it was said: people, projects, organizations, products, figures, amounts, dates
          and deadlines. Never write "the project" or "the client" where the meeting said its name.
        - Refer to a person who spoke by the name the meeting calls them, and otherwise by their speaker_label
          exactly as meeting.json writes it (for example ch1:speaker_0): a name put on that voice replaces it.
        - A decision's statement says what was decided and the reason given for it. An action's statement
          says who takes it and what they do; its due_date is the date said for it, or null.
        - Say only what the meeting said: no advice, no guesses, nothing from outside the transcript.
        - Every decision, action and open question cites the one turn it was said in: that turn's ordinal,
          its start_ms and its speaker_label exactly as meeting.json gives them, and quoted_text copied word
          for word from that turn's text.
        - Leave out anything you cannot cite that way. A statement no turn says does not belong in the answer.
        - participants lists the speaker_label of every voice that spoke, as meeting.json writes it.
        - meeting_id is the meeting_id meeting.json carries, and schema_version is "1".
        """;

    public static string ToCorrect { get; } = """
        You are given one meeting's transcript as meeting.json, the shape your answer must take as schema.md,
        the answer you gave before as previous-output.json, and what was wrong with it as what-was-wrong.md.
        Read nothing else: you have no tools.

        Answer with the corrected answer: one JSON object in exactly the shape schema.md describes, and
        nothing before or after it.

        - Where what-was-wrong.md says the shape is wrong, fix the shape and change nothing else.
        - Where it says to remove a statement, remove that statement. Do not cite it again from another turn
          and do not reword it: a statement the meeting does not support is left out.
        - Keep every statement it does not mention exactly as it was, and add none.
        """;

    public static string Example { get; } = """
        {
          "schema_version": "1",
          "meeting_id": "00000000-0000-0000-0000-000000000000",
          "abstract": "El equipo revisó el lanzamiento de la campaña y quién sigue cada frente.",
          "title": "Lanzamiento de la campaña",
          "summary": "### Contexto y propósito\nRevisar el estado de la campaña de otoño de Acme antes del lanzamiento.\n\n### Discusión\n\n#### Fecha de lanzamiento\n- ch1:speaker_0 propuso lanzar el viernes 26 de septiembre para llegar antes que la competencia.\n- ch0:speaker_0 advirtió que el diseño del correo aún no está aprobado.\n\n#### Publicidad paga\n- Se habló de 5.000 euros para anuncios, sin acordar de qué partida salen.\n\n### Riesgos\n- Si el diseño no se aprueba el jueves, el lanzamiento se retrasa.",
          "participants": ["ch1:speaker_0", "ch0:speaker_0"],
          "decisions": [
            {
              "statement": "Lanzar la campaña el viernes, para llegar antes que la competencia.",
              "evidence": {
                "utterance_ordinal": 3,
                "start_ms": 61200,
                "end_ms": 63500,
                "speaker_label": "ch1:speaker_0",
                "quoted_text": "Lanzamos la campaña el viernes."
              }
            }
          ],
          "actions": [
            {
              "statement": "ch0:speaker_0 manda el primer correo de la campaña.",
              "due_date": "2026-10-02",
              "evidence": {
                "utterance_ordinal": 7,
                "start_ms": 150400,
                "end_ms": 153800,
                "speaker_label": "ch0:speaker_0",
                "quoted_text": "Yo mando el primer correo el jueves que viene."
              }
            }
          ],
          "open_questions": [
            {
              "question": "¿Con qué presupuesto se paga la publicidad?",
              "evidence": {
                "utterance_ordinal": 9,
                "start_ms": 188000,
                "end_ms": 190200,
                "speaker_label": "ch1:speaker_0",
                "quoted_text": "Todavía no sé con qué presupuesto pagamos la publicidad."
              }
            }
          ]
        }
        """;

    public static ExtractionSchema Schema { get; } = new(
        ExtractionReader.SchemaVersion,
        """
        The answer is one JSON object with exactly these keys, and no others at any depth:

        - schema_version: the string "1".
        - meeting_id: the meeting's id, as a string.
        - abstract: one or two sentences saying what the meeting was for. Never empty.
        - title: optional. A short name for the meeting, a few words. Never empty when present.
        - summary: the whole account of the meeting, in Markdown, as the instructions describe it.
        - participants: an array of speaker labels.
        - decisions: an array of objects with "statement" and "evidence".
        - actions: an array of objects with "statement", "due_date" and "evidence"; due_date is
          "YYYY-MM-DD" or null.
        - open_questions: an array of objects with "question" and "evidence".

        evidence is an object with "utterance_ordinal", "start_ms", "end_ms", "speaker_label" and
        "quoted_text": the cited turn's ordinal, start_ms and speaker_label exactly, an end_ms no earlier
        than start_ms (it may be where the quote ends inside the turn), and quoted_text copied from that
        turn's text. statement and question are never empty.

        For example:

        """
        + Example);
}
