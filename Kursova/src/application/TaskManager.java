package application;

import javafx.collections.FXCollections;
import javafx.collections.ObservableList;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Comparator;
import java.util.List;
import java.util.Map;
import java.util.stream.Collectors;

public class TaskManager {
    private static final Path STORAGE_FILE = Path.of("airfield_repairs.txt");

    private final ObservableList<RepairTask> tasks;

    public TaskManager() {
        this.tasks = FXCollections.observableArrayList();
    }

    public void addTask(RepairTask task) {
        if (task != null) {
            tasks.add(task);
        }
    }

    public void removeTask(RepairTask task) {
        tasks.remove(task);
    }

    public ObservableList<RepairTask> getAllTasks() {
        return tasks;
    }

    public int getTotalTasks() {
        return tasks.size();
    }

    public long getActiveTasks() {
        return tasks.stream()
                .filter(t -> !RepairTask.Status.COMPLETED.equals(t.getStatus()))
                .count();
    }

    public long getCompletedTasks() {
        return tasks.stream()
                .filter(t -> RepairTask.Status.COMPLETED.equals(t.getStatus()))
                .count();
    }

    public long getCriticalTasks() {
        return tasks.stream()
                .filter(t -> RepairTask.Priority.CRITICAL.equals(t.getPriorityLevel()))
                .count();
    }

    public double getTotalBudget() {
        return tasks.stream()
                .mapToDouble(RepairTask::getEstimatedBudget)
                .sum();
    }

    public double getTotalAllocatedBudget() {
        return tasks.stream()
                .mapToDouble(RepairTask::getAllocatedBudget)
                .sum();
    }

    public double getTotalMissingBudget() {
        return tasks.stream()
                .mapToDouble(RepairTask::getMissingBudget)
                .sum();
    }

    public long getBudgetRiskTasks() {
        return tasks.stream()
                .filter(RepairTask::hasBudgetRisk)
                .count();
    }

    public double getAverageArea() {
        return tasks.stream()
                .mapToDouble(RepairTask::getArea)
                .average()
                .orElse(0.0);
    }

    public double getAverageProgress() {
        return tasks.stream()
                .mapToDouble(RepairTask::getCompletionPercentage)
                .average()
                .orElse(0.0);
    }

    public Map<String, Long> getTasksBySector() {
        return tasks.stream()
                .collect(Collectors.groupingBy(RepairTask::getSector, Collectors.counting()));
    }

    public Map<String, Long> getTasksByDefectType() {
        return tasks.stream()
                .collect(Collectors.groupingBy(RepairTask::getDefectType, Collectors.counting()));
    }

    public List<RepairTask> getCriticalTaskList() {
        return tasks.stream()
                .filter(t -> RepairTask.Priority.CRITICAL.equals(t.getPriorityLevel()))
                .sorted(Comparator.comparing(RepairTask::getDeadline))
                .toList();
    }

    public List<RepairTask> getTasksForSector(String sector) {
        return tasks.stream()
                .filter(t -> t.getSector().equalsIgnoreCase(sector))
                .sorted(Comparator.comparing(RepairTask::getDeadline))
                .toList();
    }

    public RepairTask getMostCriticalTask() {
        return tasks.stream()
                .sorted(
                        Comparator.comparing((RepairTask t) -> !RepairTask.Priority.CRITICAL.equals(t.getPriorityLevel()))
                                .thenComparing(RepairTask::getDeadline)
                )
                .findFirst()
                .orElse(null);
    }

    public void advanceTasksAutomatically() {
        tasks.stream()
                .filter(t -> !RepairTask.Status.COMPLETED.equals(t.getStatus()))
                .forEach(RepairTask::advanceAutomatically);
    }

    public void clearAll() {
        tasks.clear();
    }

    public void saveToFile() throws IOException {
        List<String> lines = tasks.stream()
                .map(RepairTask::toStorageString)
                .toList();

        Files.write(STORAGE_FILE, lines, StandardCharsets.UTF_8);
    }

    public void loadFromFile() throws IOException {
        tasks.clear();

        if (!Files.exists(STORAGE_FILE)) {
            return;
        }

        List<String> lines = Files.readAllLines(STORAGE_FILE, StandardCharsets.UTF_8);

        for (String line : lines) {
            if (line != null && !line.isBlank()) {
                tasks.add(RepairTask.fromStorageString(line));
            }
        }
    }
}