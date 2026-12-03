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
    // Topics say what kind of meeting it was rather than whose, so they become meeting types, one per
    // name whatever the case; a topic a correction is scoped to stays a label, so the correction keeps
    // its scope. A topic was always a leaf (ck_nodes_parent_kind), so no label is left without a parent.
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

            migrationBuilder.CreateTable(
                name: "meeting_types",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_meeting_types", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "meeting_type_links",
                columns: table => new
                {
                    meeting_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    meeting_type_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_meeting_type_links", x => new { x.meeting_id, x.meeting_type_id });
                    table.ForeignKey(
                        name: "fk_meeting_type_links_meeting_types_meeting_type_id",
                        column: x => x.meeting_type_id,
                        principalTable: "meeting_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_meeting_type_links_meetings_meeting_id",
                        column: x => x.meeting_id,
                        principalTable: "meetings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_meeting_types_name",
                table: "meeting_types",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_meeting_type_links_meeting_type_id",
                table: "meeting_type_links",
                column: "meeting_type_id");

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

            // Each topic that becomes a type, and the type it becomes: the earliest topic of its name.
            migrationBuilder.Sql("""
                CREATE TABLE topic_types AS
                SELECT topic.id AS node_id,
                       topic.parent_id AS parent_id,
                       (SELECT first.id FROM nodes AS first
                         WHERE first.kind = 'topic' AND first.name = topic.name COLLATE NOCASE
                           AND first.id NOT IN (SELECT node_id FROM terminology_corrections WHERE node_id IS NOT NULL)
                         ORDER BY first.created_at, first.id
                         LIMIT 1) AS type_id
                FROM nodes AS topic
                WHERE topic.kind = 'topic'
                  AND topic.id NOT IN (SELECT node_id FROM terminology_corrections WHERE node_id IS NOT NULL);
                """);

            // Parents before children, so every row's parent is already there.
            migrationBuilder.Sql("""
                INSERT INTO labels (id, parent_id, name, created_at, updated_at)
                SELECT id, parent_id, name, created_at, updated_at FROM nodes
                WHERE id NOT IN (SELECT node_id FROM topic_types)
                ORDER BY depth;
                """);

            migrationBuilder.Sql("""
                INSERT INTO meeting_types (id, name, created_at, updated_at)
                SELECT id, name, created_at, updated_at FROM nodes
                WHERE id IN (SELECT type_id FROM topic_types);
                """);

            // The three roles (work of, other side, about) become one set of labels per meeting. A meeting
            // filed under a topic that became a type keeps the project the topic was inside.
            migrationBuilder.Sql("""
                INSERT INTO meeting_labels (meeting_id, label_id, created_at)
                SELECT meeting_id, coalesce(topic.parent_id, filed.node_id), min(filed.created_at)
                FROM meeting_nodes AS filed
                LEFT JOIN topic_types AS topic ON topic.node_id = filed.node_id
                GROUP BY meeting_id, coalesce(topic.parent_id, filed.node_id);
                """);

            migrationBuilder.Sql("""
                INSERT INTO meeting_type_links (meeting_id, meeting_type_id, created_at)
                SELECT filed.meeting_id, topic.type_id, min(filed.created_at)
                FROM meeting_nodes AS filed
                JOIN topic_types AS topic ON topic.node_id = filed.node_id
                GROUP BY filed.meeting_id, topic.type_id;
                """);

            // Only the deepest label of a path is stored: one a meeting also holds a label inside of is implied.
            migrationBuilder.Sql("""
                DELETE FROM meeting_labels
                WHERE EXISTS (SELECT 1 FROM meeting_labels AS deeper
                                JOIN labels AS inside ON inside.id = deeper.label_id
                                LEFT JOIN labels AS above ON above.id = inside.parent_id
                               WHERE deeper.meeting_id = meeting_labels.meeting_id
                                 AND meeting_labels.label_id IN (inside.parent_id, above.parent_id));
                """);

            migrationBuilder.Sql("DROP TABLE topic_types;");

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
                CREATE VIRTUAL TABLE meeting_types_fts USING fts5 (
                    name,
                    content = 'meeting_types',
                    content_rowid = 'rowid'
                );
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER meeting_types_fts_after_insert AFTER INSERT ON meeting_types BEGIN
                    INSERT INTO meeting_types_fts (rowid, name) VALUES (new.rowid, new.name);
                END;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER meeting_types_fts_after_delete AFTER DELETE ON meeting_types BEGIN
                    INSERT INTO meeting_types_fts (meeting_types_fts, rowid, name) VALUES ('delete', old.rowid, old.name);
                END;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER meeting_types_fts_after_update AFTER UPDATE ON meeting_types BEGIN
                    INSERT INTO meeting_types_fts (meeting_types_fts, rowid, name) VALUES ('delete', old.rowid, old.name);
                    INSERT INTO meeting_types_fts (rowid, name) VALUES (new.rowid, new.name);
                END;
                """);

            migrationBuilder.Sql("INSERT INTO meeting_types_fts (meeting_types_fts) VALUES ('rebuild');");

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

        // Kinds and roles are gone and cannot be told back from labels.
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("The nested labels and meeting types cannot be turned back into nodes.");
    }
}
