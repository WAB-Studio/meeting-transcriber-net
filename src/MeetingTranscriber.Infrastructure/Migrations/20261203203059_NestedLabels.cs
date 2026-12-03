using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingTranscriber.Infrastructure.Migrations
{
    // Hand written: what EF generated dropped nodes first, and its ON DELETE CASCADE would have taken
    // every scoped correction with it. Here everything is copied across before anything is dropped,
    // nothing is rebuilt by EF (whose rebuilds turn foreign keys off outside the transaction), and the
    // old tables go children first, so dropping nodes has nothing left to cascade into.
    // Node ids become label ids, so the corrections scoped to a node point at the same label.
    public partial class NestedLabels : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "labels",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    parent_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    name = table.Column<string>(type: "TEXT", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_labels", x => x.id);
                    table.ForeignKey(
                        name: "fk_labels_labels_parent_id",
                        column: x => x.parent_id,
                        principalTable: "labels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "meeting_labels",
                columns: table => new
                {
                    meeting_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    label_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_meeting_labels", x => new { x.meeting_id, x.label_id });
                    table.ForeignKey(
                        name: "fk_meeting_labels_labels_label_id",
                        column: x => x.label_id,
                        principalTable: "labels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_meeting_labels_meetings_meeting_id",
                        column: x => x.meeting_id,
                        principalTable: "meetings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "person_labels",
                columns: table => new
                {
                    person_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    label_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_person_labels", x => new { x.person_id, x.label_id });
                    table.ForeignKey(
                        name: "fk_person_labels_labels_label_id",
                        column: x => x.label_id,
                        principalTable: "labels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_person_labels_people_person_id",
                        column: x => x.person_id,
                        principalTable: "people",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_labels_name",
                table: "labels",
                column: "name",
                unique: true,
                filter: "parent_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_labels_parent_id_name",
                table: "labels",
                columns: new[] { "parent_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_meeting_labels_label_id",
                table: "meeting_labels",
                column: "label_id");

            migrationBuilder.CreateIndex(
                name: "ix_person_labels_label_id",
                table: "person_labels",
                column: "label_id");

            // Parents before children, so every row's parent is already there.
            migrationBuilder.Sql("""
                INSERT INTO labels (id, parent_id, name, created_at, updated_at)
                SELECT id, parent_id, name, created_at, updated_at FROM nodes ORDER BY depth;
                """);

            // The three roles (work of, other side, about) become one set of labels per meeting.
            migrationBuilder.Sql("""
                INSERT INTO meeting_labels (meeting_id, label_id, created_at)
                SELECT meeting_id, node_id, min(created_at) FROM meeting_nodes GROUP BY meeting_id, node_id;
                """);

            // An organization somebody still belongs to becomes a label set on them by hand.
            migrationBuilder.Sql("""
                INSERT INTO person_labels (person_id, label_id, created_at)
                SELECT person_id, organization_id, min(created_at) FROM affiliations
                WHERE ended_at IS NULL
                GROUP BY person_id, organization_id;
                """);

            migrationBuilder.CreateTable(
                name: "corrections_with_labels",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    correct_text = table.Column<string>(type: "TEXT", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    match_mode = table.Column<string>(type: "TEXT", nullable: false),
                    meeting_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    label_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    wrong_text = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_terminology_corrections", x => x.id);
                    table.CheckConstraint("ck_terminology_corrections_scope", "label_id IS NULL OR meeting_id IS NULL");
                    table.ForeignKey(
                        name: "fk_terminology_corrections_labels_label_id",
                        column: x => x.label_id,
                        principalTable: "labels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_terminology_corrections_meetings_meeting_id",
                        column: x => x.meeting_id,
                        principalTable: "meetings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("""
                INSERT INTO corrections_with_labels (id, correct_text, created_at, match_mode, meeting_id, label_id, wrong_text)
                SELECT id, correct_text, created_at, match_mode, meeting_id, node_id, wrong_text FROM terminology_corrections;
                """);

            migrationBuilder.DropTable(name: "terminology_corrections");

            migrationBuilder.RenameTable(name: "corrections_with_labels", newName: "terminology_corrections");

            migrationBuilder.CreateIndex(
                name: "ix_terminology_corrections_label_id",
                table: "terminology_corrections",
                column: "label_id");

            migrationBuilder.CreateIndex(
                name: "ix_terminology_corrections_meeting_id",
                table: "terminology_corrections",
                column: "meeting_id");

            migrationBuilder.Sql("""
                CREATE VIRTUAL TABLE labels_fts USING fts5 (
                    name,
                    content = 'labels',
                    content_rowid = 'rowid'
                );
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER labels_fts_after_insert AFTER INSERT ON labels BEGIN
                    INSERT INTO labels_fts (rowid, name) VALUES (new.rowid, new.name);
                END;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER labels_fts_after_delete AFTER DELETE ON labels BEGIN
                    INSERT INTO labels_fts (labels_fts, rowid, name) VALUES ('delete', old.rowid, old.name);
                END;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER labels_fts_after_update AFTER UPDATE ON labels BEGIN
                    INSERT INTO labels_fts (labels_fts, rowid, name) VALUES ('delete', old.rowid, old.name);
                    INSERT INTO labels_fts (rowid, name) VALUES (new.rowid, new.name);
                END;
                """);

            migrationBuilder.Sql("INSERT INTO labels_fts (labels_fts) VALUES ('rebuild');");

            migrationBuilder.Sql("""
                DROP TRIGGER nodes_fts_after_insert;
                DROP TRIGGER nodes_fts_after_delete;
                DROP TRIGGER nodes_fts_after_update;
                DROP TABLE nodes_fts;
                """);

            migrationBuilder.DropTable(name: "template_nodes");
            migrationBuilder.DropTable(name: "template_people");
            migrationBuilder.DropTable(name: "templates");
            migrationBuilder.DropTable(name: "meeting_people");
            migrationBuilder.DropTable(name: "affiliations");
            migrationBuilder.DropTable(name: "meeting_nodes");
            migrationBuilder.DropTable(name: "nodes");
        }

        // Kinds and roles are gone and cannot be told back from labels: going back is the backup
        // CorpusDatabase takes before migrating.
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("The nested labels cannot be turned back into nodes; restore the backup taken before migrating.");
    }
}
