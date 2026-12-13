// Islet in the KDE panel: the line Islet's pill would show, with its equalizer. A click opens
// or closes Islet. It reads Islet over D-Bus (me.rexsystems.Islet) and starts it if needed.
import QtQuick
import QtQuick.Layouts
import org.kde.plasma.plasmoid
import org.kde.plasma.core as PlasmaCore
import org.kde.plasma.plasma5support as P5Support
import org.kde.plasma.workspace.dbus as DBus

PlasmoidItem {
    id: root

    property string line: ""
    property string title: ""
    property string artist: ""
    property bool playing: false
    property color accent: "#ffb547"
    readonly property bool running: watcher.registered

    preferredRepresentation: compactRepresentation
    Plasmoid.backgroundHints: PlasmaCore.Types.NoBackground
    toolTipMainText: title.length > 0 ? title : "Islet"
    toolTipSubText: running ? artist : "Click to start Islet"

    DBus.DBusServiceWatcher {
        id: watcher
        busType: DBus.BusType.Session
        watchedService: "me.rexsystems.Islet"
    }

    function call(member) {
        return DBus.SessionBus.asyncCall({
            service: "me.rexsystems.Islet",
            path: "/me/rexsystems/Islet",
            iface: "me.rexsystems.Islet",
            member: member
        });
    }

    Timer {
        interval: 400
        repeat: true
        running: root.running
        triggeredOnStart: true
        onTriggered: {
            const reply = root.call("StateJson");
            reply.finished.connect(() => {
                if (reply.isError || !reply.value) return;
                // Strings arrive wrapped, with the text in .value.
                const raw = typeof reply.value === "string" ? reply.value : reply.value.value;
                try {
                    const s = JSON.parse(raw);
                    root.line = s.line; root.title = s.title; root.artist = s.artist;
                    root.playing = s.playing;
                    if (s.accent) root.accent = s.accent;
                } catch (e) {}
            });
        }
    }

    P5Support.DataSource {
        id: shell
        engine: "executable"
        onNewData: (source) => disconnectSource(source)
    }

    function toggle() {
        if (running) root.call("Toggle");
        else shell.connectSource("islet --open");
    }

    compactRepresentation: MouseArea {
        id: area
        hoverEnabled: true
        onClicked: root.toggle()

        readonly property bool vertical: Plasmoid.formFactor === PlasmaCore.Types.Vertical
        Layout.minimumWidth: vertical ? -1 : pill.implicitWidth
        Layout.preferredWidth: vertical ? -1 : pill.implicitWidth
        Layout.minimumHeight: vertical ? pill.implicitHeight : -1

        Rectangle {
            id: pill
            anchors.centerIn: parent
            height: Math.min(parent.height - 6, 30)
            implicitHeight: 30
            implicitWidth: row.implicitWidth + 24
            radius: height / 2
            color: Qt.rgba(0.043, 0.043, 0.051, area.containsMouse ? 0.92 : 0.8)
            border.width: 1
            border.color: Qt.rgba(1, 1, 1, area.containsMouse ? 0.22 : 0.1)
            Behavior on implicitWidth { NumberAnimation { duration: 260; easing.type: Easing.OutCubic } }

            RowLayout {
                id: row
                anchors.centerIn: parent
                spacing: 8

                Text {
                    text: !root.running ? "Islet" : (root.line.length > 0 ? root.line : "Islet")
                    color: root.running ? "#F7F7F5" : "#D6D6DE"
                    font.pixelSize: 12
                    elide: Text.ElideRight
                    Layout.maximumWidth: 240
                }

                Row {
                    spacing: 2
                    visible: root.playing
                    Layout.alignment: Qt.AlignVCenter
                    Repeater {
                        model: 4
                        Rectangle {
                            required property int index
                            width: 3
                            radius: 1.5
                            color: root.accent
                            anchors.verticalCenter: parent.verticalCenter
                            height: 4
                            SequentialAnimation on height {
                                running: root.playing
                                loops: Animation.Infinite
                                NumberAnimation { to: 6 + (index * 5) % 9; duration: 180 + index * 40; easing.type: Easing.OutQuad }
                                NumberAnimation { to: 3; duration: 200 + index * 30; easing.type: Easing.InQuad }
                            }
                        }
                    }
                }
            }
        }
    }

    fullRepresentation: compactRepresentation
}
