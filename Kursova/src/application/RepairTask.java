package application;

import javafx.beans.property.*;

import java.time.LocalDate;
import java.time.temporal.ChronoUnit;
import java.util.Locale;

public class RepairTask {
    private static int nextId = 1;

    private final IntegerProperty id;
    private final StringProperty sector;
    private final StringProperty defectType;
    private final DoubleProperty area;
    private final DoubleProperty completionPercentage;
    private final ObjectProperty<LocalDate> deadline;
    private final StringProperty priorityLevel;
    private final StringProperty status;
    private final DoubleProperty estimatedBudget;
    private final DoubleProperty allocatedBudget;

    public static class Status {
        public static final String PLANNED = "PLANNED";
        public static final String IN_PROGRESS = "IN_PROGRESS";
        public static final String COMPLETED = "COMPLETED";

        private Status() {
        }
    }

    public static class Priority {
        public static final String LOW = "LOW";
        public static final String NORMAL = "NORMAL";
        public static final String HIGH = "HIGH";
        public static final String CRITICAL = "CRITICAL";

        private Priority() {
        }
    }

    public RepairTask(String sector, String defectType, double area, LocalDate deadline, int progressPercent) {
        this(nextId++, sector, defectType, area, deadline, progressPercent, 0.0);
    }

    public RepairTask(int id, String sector, String defectType, double area, LocalDate deadline, int progressPercent, double allocatedBudget) {
        this.id = new SimpleIntegerProperty(id);
        this.sector = new SimpleStringProperty(normalizeSector(sector));
        this.defectType = new SimpleStringProperty(defectType == null || defectType.isBlank() ? "Unknown defect" : defectType.trim());
        this.area = new SimpleDoubleProperty(Math.max(area, 1.0));
        this.completionPercentage = new SimpleDoubleProperty(clamp(progressPercent / 100.0, 0.0, 1.0));
        this.deadline = new SimpleObjectProperty<>(deadline == null ? LocalDate.now().plusDays(7) : deadline);
        this.priorityLevel = new SimpleStringProperty();
        this.status = new SimpleStringProperty();
        this.estimatedBudget = new SimpleDoubleProperty();
        this.allocatedBudget = new SimpleDoubleProperty(Math.max(allocatedBudget, 0.0));

        recalculateDerivedFields();
        nextId = Math.max(nextId, id + 1);

        if (this.allocatedBudget.get() <= 0.0) {
            this.allocatedBudget.set(calculateDefaultAllocatedBudget());
        }
    }

    private String normalizeSector(String value) {
        if (value == null || value.isBlank()) {
            return "A1";
        }
        return value.trim().toUpperCase(Locale.ROOT);
    }

    private void recalculateDerivedFields() {
        status.set(resolveStatus());
        priorityLevel.set(resolvePriority());
        estimatedBudget.set(calculateEstimatedBudgetInternal());
    }

    private String resolveStatus() {
        if (getCompletionPercentage() >= 1.0) {
            return Status.COMPLETED;
        }
        if (getCompletionPercentage() <= 0.0) {
            return Status.PLANNED;
        }
        return Status.IN_PROGRESS;
    }

    private String resolvePriority() {
        String defect = getDefectType().toUpperCase(Locale.ROOT);
        long daysToDeadline = ChronoUnit.DAYS.between(LocalDate.now(), getDeadline());

        boolean criticalDefect =
                defect.contains("STRUCTURAL")
                        || defect.contains("FAILURE")
                        || defect.contains("CRACK")
                        || defect.contains("POTHOLE")
                        || defect.contains("DEFORMATION")
                        || defect.contains("SINKING")
                        || defect.contains("FOD")
                        || defect.contains("ТРИЩИН")
                        || defect.contains("РУЙНУВАН");

        if (criticalDefect || getArea() >= 280 || daysToDeadline <= 2) {
            return Priority.CRITICAL;
        }
        if (getArea() >= 160 || daysToDeadline <= 5) {
            return Priority.HIGH;
        }
        if (getArea() >= 70 || daysToDeadline <= 10) {
            return Priority.NORMAL;
        }
        return Priority.LOW;
    }

    private double calculateEstimatedBudgetInternal() {
        double baseRatePerSquareMeter = switch (getPriorityLevel()) {
            case Priority.CRITICAL -> 145.0;
            case Priority.HIGH -> 115.0;
            case Priority.NORMAL -> 88.0;
            default -> 65.0;
        };

        String defect = getDefectType().toUpperCase(Locale.ROOT);
        double defectMultiplier = 1.0;

        if (defect.contains("STRUCTURAL") || defect.contains("FAILURE") || defect.contains("РУЙНУВАННЯ")) {
            defectMultiplier = 1.45;
        } else if (defect.contains("CRACK") || defect.contains("ТРІЩИНИ")) {
            defectMultiplier = 1.20;
        } else if (defect.contains("POTHOLE")) {
            defectMultiplier = 1.15;
        } else if (defect.contains("DEFORMATION") || defect.contains("JOINT")) {
            defectMultiplier = 1.10;
        }

        long daysLeft = getDaysLeft();
        double urgencyMultiplier = daysLeft <= 2 ? 1.18 : daysLeft <= 5 ? 1.10 : 1.0;

        return getArea() * baseRatePerSquareMeter * defectMultiplier * urgencyMultiplier;
    }

    private double calculateDefaultAllocatedBudget() {
        double estimated = getEstimatedBudget();

        double ratio = switch (getPriorityLevel()) {
            case Priority.CRITICAL -> 0.97;
            case Priority.HIGH -> 1.02;
            case Priority.NORMAL -> 1.06;
            default -> 1.10;
        };

        return estimated * ratio;
    }

    private double clamp(double value, double min, double max) {
        return Math.max(min, Math.min(max, value));
    }

    public void setCompletionPercentage(double value) {
        completionPercentage.set(clamp(value, 0.0, 1.0));
        recalculateDerivedFields();
    }

    public void advanceAutomatically() {
        if (Status.COMPLETED.equals(getStatus())) {
            return;
        }

        double step = switch (getPriorityLevel()) {
            case Priority.CRITICAL -> 0.03;
            case Priority.HIGH -> 0.04;
            case Priority.NORMAL -> 0.05;
            default -> 0.06;
        };

        if (getArea() > 250) {
            step -= 0.01;
        } else if (getArea() < 60) {
            step += 0.01;
        }

        long daysLeft = getDaysLeft();
        if (daysLeft <= 3) {
            step += 0.01;
        }

        setCompletionPercentage(getCompletionPercentage() + Math.max(step, 0.01));
    }

    public void markCompleted() {
        setCompletionPercentage(1.0);
    }

    public String toStorageString() {
        return getId() + ";" +
                getSector() + ";" +
                getDefectType().replace(";", ",") + ";" +
                getArea() + ";" +
                getCompletionPercentage() + ";" +
                getDeadline() + ";" +
                getAllocatedBudget();
    }

    public static RepairTask fromStorageString(String line) {
        String[] p = line.split(";", -1);
        int id = Integer.parseInt(p[0]);
        String sector = p[1];
        String defect = p[2];
        double area = Double.parseDouble(p[3]);
        double progress = Double.parseDouble(p[4]);
        LocalDate deadline = LocalDate.parse(p[5]);
        double allocated = Double.parseDouble(p[6]);

        return new RepairTask(id, sector, defect, area, deadline, (int) Math.round(progress * 100), allocated);
    }

    public int getId() {
        return id.get();
    }

    public IntegerProperty idProperty() {
        return id;
    }

    public String getSector() {
        return sector.get();
    }

    public StringProperty sectorProperty() {
        return sector;
    }

    public String getDefectType() {
        return defectType.get();
    }

    public void setDefectType(String value) {
        if (value == null || value.isBlank()) {
            throw new IllegalArgumentException("Некоректна назва дефекту");
        }
        defectType.set(value.trim());
        recalculateDerivedFields();
    }

    public StringProperty defectTypeProperty() {
        return defectType;
    }

    public double getArea() {
        return area.get();
    }

    public DoubleProperty areaProperty() {
        return area;
    }

    public double getCompletionPercentage() {
        return completionPercentage.get();
    }

    public DoubleProperty completionPercentageProperty() {
        return completionPercentage;
    }

    public LocalDate getDeadline() {
        return deadline.get();
    }

    public ObjectProperty<LocalDate> deadlineProperty() {
        return deadline;
    }

    public String getPriorityLevel() {
        return priorityLevel.get();
    }

    public StringProperty priorityLevelProperty() {
        return priorityLevel;
    }

    public String getStatus() {
        return status.get();
    }

    public StringProperty statusProperty() {
        return status;
    }

    public double getEstimatedBudget() {
        return estimatedBudget.get();
    }

    public DoubleProperty estimatedBudgetProperty() {
        return estimatedBudget;
    }

    public double getAllocatedBudget() {
        return allocatedBudget.get();
    }

    public DoubleProperty allocatedBudgetProperty() {
        return allocatedBudget;
    }

    public double getMissingBudget() {
        return Math.max(0.0, getEstimatedBudget() - getAllocatedBudget());
    }

    public boolean hasBudgetRisk() {
        return getMissingBudget() > 0.0;
    }

    public long getDaysLeft() {
        return ChronoUnit.DAYS.between(LocalDate.now(), getDeadline());
    }

    @Override
    public String toString() {
        return String.format(
                "#%d | sector=%s | defect=%s | area=%.1f m² | progress=%.0f%% | deadline=%s | priority=%s | budgetNeeded=%.0f | allocated=%.0f | missing=%.0f",
                getId(),
                getSector(),
                getDefectType(),
                getArea(),
                getCompletionPercentage() * 100,
                getDeadline(),
                getPriorityLevel(),
                getEstimatedBudget(),
                getAllocatedBudget(),
                getMissingBudget()
        );
    }
}