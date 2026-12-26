package application;

import javafx.application.Platform;
import javafx.geometry.Insets;
import javafx.scene.control.Button;
import javafx.scene.control.Label;
import javafx.scene.control.TextArea;
import javafx.scene.layout.BorderPane;
import javafx.scene.layout.HBox;

import java.time.LocalTime;
import java.time.format.DateTimeFormatter;

public class LogController {
    private final TextArea logArea;
    private final DateTimeFormatter timeFormatter = DateTimeFormatter.ofPattern("HH:mm:ss");

    public LogController() {
        logArea = new TextArea();
        logArea.setEditable(false);
        logArea.setWrapText(true);
        logArea.setPrefHeight(150);
        logArea.getStyleClass().add("console");
    }

    public void log(String message) {
        Platform.runLater(() -> {
            String time = LocalTime.now().format(timeFormatter);
            logArea.appendText("[" + time + "] " + message + System.lineSeparator());
            logArea.setScrollTop(Double.MAX_VALUE);
        });
    }

    public void clear() {
        Platform.runLater(logArea::clear);
    }

    public BorderPane createPanel() {
        BorderPane panel = new BorderPane();
        panel.getStyleClass().add("console-panel");
        panel.setPadding(new Insets(0));

        Label title = new Label("СИСТЕМНИЙ ЛОГ");
        title.getStyleClass().add("console-title");

        Button clearButton = new Button("ОЧИСТИТИ");
        clearButton.getStyleClass().add("secondary-button");
        clearButton.setOnAction(e -> {
            clear();
            log("Журнал очищено");
        });

        HBox topBar = new HBox(10, title, clearButton);
        topBar.setPadding(new Insets(8, 10, 8, 10));

        panel.setTop(topBar);
        panel.setCenter(logArea);
        return panel;
    }
}